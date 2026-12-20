import { randomUUID } from 'node:crypto';
import { expect, Page, test } from '@playwright/test';

async function mapCsv(page: Page, name: string, rows: string) {
  await page.getByRole('button', { name: 'Import CSV' }).first().click();
  await page.getByLabel('CSV file').setInputFiles({
    name: 'measurements.csv',
    mimeType: 'text/csv',
    buffer: Buffer.from('unused,measurement,"time, UTC"\n' + rows)
  });
  await page.getByLabel('Timestamp column').selectOption('time, UTC');
  await page.getByLabel('Value column').selectOption('measurement');
  await page.getByLabel('Series name').fill(name);
  await page.getByLabel('Unit').fill('kPa');
  await page.getByRole('button', { name: 'Import series' }).click();
}

async function add(page: Page, name: string, rows: string) {
  await mapCsv(page, name, rows);
  await expect(page.getByRole('dialog')).toBeHidden();
  const button = page.getByRole('button', { name: 'Add ' + name + ' to sheet' });
  await button.focus();
  await button.press('Enter');
  await expect(page.getByRole('columnheader', { name })).toBeVisible();
}

test('mapping a large file keeps the chosen period when alignment changes', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Import CSV' }).first().click();
  await page.getByLabel('CSV file').setInputFiles({
    name: 'daily.csv',
    mimeType: 'text/csv',
    buffer: Buffer.from('time,value\n' + '2026-03-01T00:00:00Z,1\n'.repeat(5000))
  });
  await expect(page.getByLabel('Timestamp column')).toHaveValue('time');
  await page.getByRole('combobox', { name: 'Period' }).selectOption('Day');
  const alignment = page.getByRole('combobox', { name: 'Alignment' });
  await expect(alignment).toHaveValue('UTC');
  await alignment.selectOption('Unrestricted');
  await expect(page.getByRole('alert')).toContainText('Select UTC');
  await alignment.selectOption('UTC');
  await expect(page.getByRole('combobox', { name: 'Period' })).toHaveValue('Day');
});

test('invalid input explains the row error without publishing a source', async ({ page }) => {
  const name = 'Invalid ' + randomUUID();
  await page.goto('/');
  await mapCsv(page, name, 'a,NaN,2026-03-01T00:00:00Z');
  await expect(page.getByRole('alert')).toContainText(/finite|number/i);
  await page.getByRole('button', { name: 'Cancel' }).click();
  await page.getByLabel('Search series').fill(name);
  await expect(page.getByText('No matching series')).toBeVisible();
});

test('same-origin import, saved sparse sheet and nonduplicated cursor pages', async ({ page }) => {
  const id = randomUUID().slice(0, 6);
  const a = 'Inlet pressure ' + id;
  const b = 'Outlet pressure ' + id;
  const requests = new Set<string>();
  page.on('request', request => {
    if (['xhr', 'fetch'].includes(request.resourceType())) requests.add(new URL(request.url()).origin);
  });
  await page.goto('/');
  await expect(page.getByText('Saved', { exact: true })).toBeVisible();
  const points = Array.from({ length: 200 }, (_, i) =>
    'a,' + i + ',2026-03-01T00:00:00.' + (123456 + i) + 'Z'
  );
  await add(page, a, points.join('\n'));
  await add(page, b, 'b,24.5,2026-03-01T00:00:00.123457Z\nb,12,2026-03-02T00:00:00Z');

  const headers = page.getByRole('columnheader');
  const versions = () => headers.evaluateAll(items => items.slice(1).map(item => item.getAttribute('data-version')));
  const saved = await versions();
  expect(saved).toHaveLength(2);
  expect(saved.every(Boolean)).toBe(true);
  await page.reload();
  await expect(headers).toHaveCount(3);
  expect(await versions()).toEqual(saved);
  expect([...requests]).toEqual([new URL(page.url()).origin]);

  const rows = page.locator('tbody tr');
  await expect(rows).toHaveCount(200);
  await expect(rows.first().locator('th,td')).toHaveText(['2026-03-01 00:00:00.123456', '0', '—']);
  await expect(rows.nth(1).locator('td')).toHaveText(['1', '24.5']);
  await expect(rows.last().locator('td')).toHaveText(['199', '—']);
  await page.getByRole('button', { name: 'Next page' }).click();
  await expect(rows).toHaveCount(1);
  await expect(rows.first().locator('td')).toHaveText(['—', '12']);
  await expect(page.getByRole('button', { name: 'Next page' })).toBeDisabled();
  // A second tab changes the saved layout while the first is inspecting page two.
  const other = await page.context().newPage();
  await other.goto('/');
  await other.getByRole('button', { name: 'Options for ' + b }).click();
  await other.getByRole('menuitem', { name: 'Move left' }).click();
  await expect(other.getByRole('columnheader').nth(1)).toContainText(b);
  await other.close();

  await page.getByRole('button', { name: 'Previous page' }).click();
  await expect(rows).toHaveCount(200);
  expect(await versions()).toEqual(saved);
  await page.getByRole('button', { name: 'Options for ' + b }).click();
  await page.getByRole('menuitem', { name: 'Remove column' }).click();
  await expect(page.getByRole('alert')).toContainText('sheet changed elsewhere');
  await expect(headers.nth(1)).toContainText(b);
  await page.reload();
  await expect(headers.nth(1)).toContainText(b);
  expect(await versions()).toEqual([saved[1], saved[0]]);
});
