import { randomUUID } from 'node:crypto';
import { expect, Page, test } from '@playwright/test';
import type { Series, SeriesStatus } from '../src/app/api';

const api = '/api/v1';

async function input(page: Page, name: string, rows: string) {
  const response = await page.request.post(api + '/series/imports', {
    headers: { 'Idempotency-Key': randomUUID() },
    multipart: {
      displayName: name, unit: 'kW', period: 'Hour', alignment: 'UTC', timestampColumn: 'time', valueColumn: 'value',
      file: { name: 'hourly.csv', mimeType: 'text/csv', buffer: Buffer.from('time,value\n' + rows) }
    }
  });
  expect(response.status()).toBe(202);
  const { statusUrl } = await response.json();
  await expect.poll(async () => (await (await page.request.get(statusUrl)).json()).status).toBe('Succeeded');
  const library = await page.request.get(api + '/series', { params: { search: name } });
  return (await library.json()).items[0] as Series;
}

test('sparse daily totals survive a failed policy change, upstream retry, reload and correction', async ({ page }) => {
  test.setTimeout(Math.max(test.info().timeout, 90000));
  const key = randomUUID().slice(0, 8);
  const total = 'total_' + key;
  const twice = 'twice_' + key;
  const a = await input(page, 'East ' + key, '2038-05-01T00:00:00Z,0\n2038-05-01T02:00:00Z,7\n2038-05-03T00:00:00Z,3');
  const b = await input(page, 'West ' + key, '2038-05-01T00:00:00Z,2\n2038-05-03T00:00:00Z,4');
  await page.goto('/');
  const dialog = page.getByRole('dialog');
  await page.getByRole('button', { name: 'New sheet' }).first().click();
  await dialog.getByLabel('Sheet title').fill('Release ' + key);
  await dialog.getByRole('button', { name: 'Create sheet' }).click();
  await expect(page.getByRole('combobox', { name: 'Switch sheet' }).locator('option:checked')).toHaveText('Release ' + key);

  const policy = dialog.getByLabel('Missing-value policy');
  const header = (name: string) => page.getByRole('columnheader', { name });
  const cells = page.locator('.sheet tbody td');
  const refresh = page.getByRole('button', { name: 'Refresh to latest' });
  const save = dialog.getByRole('button', { name: 'Save formula' });
  const create = async (name: string, expression: string, preview: string[]) => {
    await page.getByRole('button', { name: 'New formula' }).click();
    await dialog.getByLabel('Series name').fill(name);
    await dialog.getByLabel('Formula name').fill(name);
    await dialog.getByLabel('Expression').fill(expression);
    await dialog.getByLabel('From (UTC, inclusive)').fill('2038-05-01');
    await dialog.getByLabel('To (UTC, exclusive)').fill('2038-05-04');
    if (name === total) await policy.selectOption('UnionWithZero');
    await dialog.getByRole('button', { name: 'Preview', exact: true }).click();
    await expect(dialog.getByRole('cell')).toHaveText(preview);
    const accepted = page.waitForResponse('**/series/derived');
    await save.click();
    const { seriesId } = await (await accepted).json();
    await expect(header(name)).toContainText('Follow Current');
    if (!(await header(name).getAttribute('data-version'))) await refresh.click({ timeout: 15000 });
    await expect(header(name)).toHaveAttribute('data-version', /.+/);
    return seriesId;
  };
  const edit = async () => {
    await header(total).getByRole('button', { name: 'Options for ' + total }).click();
    await page.getByRole('menuitem', { name: 'Edit formula' }).click();
    await expect(policy).toBeEnabled();
  };

  await page.getByRole('searchbox').fill(a.displayName);
  await page.getByRole('button', { name: 'Add ' + a.displayName + ' to sheet' }).press('Enter');
  await expect(header(a.displayName)).toBeVisible();
  const id = await create(total, 'sum(' + a.formulaName + ' + ' + b.formulaName + ', 1d)', ['9', '7']);
  await create(twice, total + ' * 2', ['18', '14']);
  // Only the source has a 02:00 reading. The entire second day is absent.
  const baseline = ['0', '9', '18', '7', '—', '—', '3', '7', '14'];
  await expect(cells).toHaveText(baseline);
  const version = await header(total).getAttribute('data-version');
  await edit();
  await expect(policy).toHaveValue('UnionWithZero');
  await policy.selectOption('Throw');
  await save.click();
  await expect(header(total)).toContainText('Failed', { timeout: 15000 });
  await expect(header(twice)).toContainText('Stale', { timeout: 15000 });
  await expect(cells).toHaveText(baseline);

  await header(twice).getByRole('button', { name: 'Calculation status for ' + twice }).click();
  await expect(dialog).toContainText('Resolve these upstream calculations first');
  await expect(dialog.getByRole('button', { name: 'Retry calculation' })).toHaveCount(0);
  const status = async (): Promise<SeriesStatus> => (await page.request.get(api + '/series/' + id + '/status')).json();
  const attempt = (await status()).attemptId;
  const retried = page.waitForResponse('**/series/' + id + '/recalculation?*');
  await dialog.getByRole('button', { name: 'Retry ' + total }).click();
  expect((await retried).status()).toBe(202);
  await expect.poll(async () => {
    const next = await status();
    return next.freshness === 'Failed' && next.attemptId !== attempt;
  }).toBe(true);
  await page.reload();
  await expect(header(total)).toHaveAttribute('data-version', version!);
  await expect(cells).toHaveText(baseline);
  await edit();
  await expect(policy).toHaveValue('Throw');
  await policy.selectOption('Intersection');
  await save.click();
  await expect(header(twice).locator('.freshness')).toHaveText(/Current\s*·\s*Showing earlier values/, { timeout: 15000 });
  await expect(cells).toHaveText(baseline);
  await refresh.click();
  const corrected = ['0', '2', '4', '7', '—', '—', '3', '7', '14'];
  await expect(cells).toHaveText(corrected);
  const published = await header(total).getAttribute('data-version');
  await page.getByRole('button', { name: 'Roll-up' }).click();
  await dialog.getByLabel('Operation').selectOption('count');
  await dialog.getByLabel('Bucket period').selectOption('1mo');
  await dialog.getByRole('button', { name: 'Apply' }).click();
  await expect(cells).toHaveText(['3', '2', '2']);
  await expect(header(total)).toContainText('count');
  await expect(header(total)).toHaveAttribute('data-version', published!);
  await page.reload();
  await expect(cells).toHaveText(corrected);
  await expect(header(total)).not.toHaveAttribute('data-version', version!);
});
