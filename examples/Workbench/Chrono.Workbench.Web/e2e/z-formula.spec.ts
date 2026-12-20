import { randomUUID } from 'node:crypto';
import { expect, Page, test } from '@playwright/test';
import type { Series } from '../src/app/api';

const api = '/api/v1';
const from = '2040-04-01';
const to = '2040-04-06';

async function source(page: Page, displayName: string, values: (number | null)[], unit = 'kPa'): Promise<Series> {
  const rows = values.flatMap((value, i) => value === null ? [] : ['2040-04-0' + (i + 1) + 'T00:00:00Z,' + value]);
  const response = await page.request.post(api + '/series/imports', {
    headers: { 'Idempotency-Key': randomUUID() },
    multipart: {
      displayName, unit, period: 'Day', alignment: 'UTC', timestampColumn: 'time', valueColumn: 'value',
      file: { name: 'data.csv', mimeType: 'text/csv', buffer: Buffer.from('time,value\n' + rows.join('\n')) }
    }
  });
  expect(response.status()).toBe(202);
  const { statusUrl } = await response.json();
  await expect.poll(async () => (await (await page.request.get(statusUrl)).json()).status).toBe('Succeeded');
  const library = await page.request.get(api + '/series', { params: { search: displayName } });
  return (await library.json()).items[0];
}

async function start(page: Page, name: string) {
  await page.goto('/');
  await page.getByRole('button', { name: 'New formula' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Series name').fill(name);
  await dialog.getByLabel('Formula name').fill(name);
  await dialog.getByLabel('From (UTC, inclusive)').fill(from);
  await dialog.getByLabel('To (UTC, exclusive)').fill(to);
  return dialog;
}

test('preview locates diagnostics, cancels obsolete drafts and preserves exact sparse inputs', async ({ page }) => {
  const id = randomUUID().slice(0, 8);
  const a = await source(page, 'Left ' + id, [3, 0, null, 2]);
  const b = await source(page, 'Right ' + id, [5, 0, 7]);
  const c = await source(page, 'Temperature ' + id, [18], 'K');
  const dialog = await start(page, 'draft_' + id);
  const expression = dialog.getByLabel('Expression');
  const preview = dialog.getByRole('button', { name: 'Preview', exact: true });
  const issue = dialog.getByRole('alert');
  await dialog.getByLabel('Search series').fill(a.displayName);
  await dialog.getByRole('button', { name: 'Insert ' + a.displayName }).click();
  await expect(expression).toHaveValue(a.formulaName);
  await expression.fill(a.formulaName + ' + unknown');
  await preview.click();
  await expect(issue).toContainText(/unknown formula name/i);
  await issue.getByRole('button').click();
  expect(await expression.evaluate((field: HTMLTextAreaElement) =>
    field.value.slice(field.selectionStart, field.selectionEnd))).toBe('unknown');

  await expression.fill(a.formulaName + ' + ' + c.formulaName);
  await preview.click();
  await expect(issue).toContainText(/units/i);
  await expression.fill(a.formulaName + ' + (');
  await dialog.getByRole('button', { name: 'Save formula' }).click();
  await expect(issue).toContainText('Position');
  await expect(expression).toHaveValue(a.formulaName + ' + (');

  let release!: () => void;
  const wait = new Promise<void>(resolve => release = resolve);
  await page.route('**/formula-previews', async route => {
    await wait;
    await route.continue();
  }, { times: 1 });
  await expression.fill('obsolete');
  const requested = page.waitForRequest('**/formula-previews');
  await preview.click();
  await requested;
  await expression.fill(a.formulaName + ' + ' + b.formulaName + ' * 2');
  await preview.click();
  const table = dialog.getByRole('table', { name: 'Formula preview' });
  await expect(table.getByRole('cell')).toHaveText(['13', '0']);
  release();
  await dialog.getByText('Preview input versions', { exact: false }).click();
  await expect(dialog).toContainText(a.currentVersionId!);
  await expect(dialog).toContainText(b.currentVersionId!);
  await expect(issue).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toBeHidden();
  await page.getByLabel('Search series').fill('draft_' + id);
  await expect(page.getByText('No matching series')).toBeVisible();
});

test('accepted calculation follows current, refreshes explicitly and retains origin on reload and failure', async ({ page }) => {
  const name = 'result_' + randomUUID().slice(0, 8);
  const input = await source(page, 'Pressure ' + name, [4, 0]);
  const dialog = await start(page, name);
  const expression = dialog.getByLabel('Expression');
  const save = dialog.getByRole('button', { name: 'Save formula' });
  const header = page.getByRole('columnheader', { name });
  const refresh = page.getByRole('button', { name: 'Refresh to latest' });
  const options = page.getByRole('button', { name: 'Options for ' + name, exact: true });
  const edit = async () => {
    await options.click();
    await page.getByRole('menuitem', { name: 'Edit formula' }).click();
    await expect(expression).toBeEnabled();
  };
  await expression.fill(input.formulaName + ' * 2');

  // Hold just the layout request so the acceptance state is observable even with a fast worker.
  let release!: () => void;
  const wait = new Promise<void>(resolve => release = resolve);
  await page.route('**/sheets/*', async route => {
    if (route.request().method() === 'PUT') await wait;
    await route.continue();
  }, { times: 1 });
  await save.click();
  await expect(page.getByText('Adding ' + name + ' · Follow Current · Recalculating')).toBeVisible();
  release();
  await expect(header).toContainText('Follow Current');
  if (!(await header.getAttribute('data-version'))) await refresh.click();
  await expect(header).toHaveAttribute('data-version', /.+/);
  const initial = await header.getAttribute('data-version');
  await page.getByRole('button', { name: 'All dates' }).click();
  await dialog.getByLabel('From (inclusive)').fill(from);
  await dialog.getByLabel('To (exclusive)').fill(to);
  await dialog.getByRole('button', { name: 'Apply' }).click();
  const cells = page.locator('.sheet tbody td:last-child');
  await expect(cells).toHaveText(['8', '0']);
  await edit();
  await expect(expression).toHaveValue(input.formulaName + ' * 2');
  await expression.fill(input.formulaName + ' + 3');
  await save.click();
  await expect(refresh).toBeVisible({ timeout: 15000 });
  await expect(header).toHaveAttribute('data-version', initial!);
  await expect(cells).toHaveText(['8', '0']);
  await refresh.click();
  await expect(cells).toHaveText(['7', '3']);
  const revised = await header.getAttribute('data-version');
  expect(revised).not.toBe(initial);

  await edit();
  await expression.fill(input.formulaName + ' / 0');
  await save.click();
  await expect(header).toContainText('Failed', { timeout: 15000 });
  await expect(cells).toHaveText(['7', '3']);
  await page.reload();
  await expect(header).toHaveAttribute('data-version', revised!);
  await options.click();
  await page.getByRole('menuitem', { name: 'View origin' }).click();
  await expect(dialog).toContainText(input.formulaName + ' + 3');
  await expect(dialog).toContainText(input.currentVersionId!);
  await expect(dialog).toContainText(revised!);
});

test('a lost create response uses the same key and a failed sheet write retries only the column', async ({ page }) => {
  const name = 'retry_' + randomUUID().slice(0, 8);
  const input = await source(page, 'Source ' + name, [7]);
  const dialog = await start(page, name);
  await dialog.getByLabel('Expression').fill(input.formulaName + ' * 4');
  const keys: string[] = [];
  await page.route('**/series/derived', async route => {
    keys.push(route.request().headers()['idempotency-key']);
    if (keys.length === 1) {
      expect((await route.fetch()).status()).toBe(202);
      await route.abort();
    } else await route.continue();
  });
  await page.route('**/sheets/*', async route => {
    expect(route.request().method()).toBe('PUT');
    await route.abort();
  }, { times: 1 });
  await dialog.getByRole('button', { name: 'Save formula' }).click();
  await dialog.getByRole('button', { name: 'Retry save' }).click();
  await expect(page.getByText(/created and remains in the library/)).toBeVisible();
  await page.getByRole('button', { name: 'Retry column addition' }).click();
  await expect(page.getByRole('columnheader', { name })).toHaveCount(1);
  expect(keys).toHaveLength(2);
  expect(keys[0]).toBeTruthy();
  expect(keys[1]).toBe(keys[0]);
});
