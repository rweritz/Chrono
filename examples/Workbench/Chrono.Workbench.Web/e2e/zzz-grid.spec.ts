import { randomUUID } from 'node:crypto';
import { expect, Page, Route, test } from '@playwright/test';

const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true });
const header = (page: Page, name: string) => page.getByRole('columnheader', { name });
const titles = (page: Page) => page.getByRole('combobox', { name: 'Switch sheet' });
const menu = (page: Page, name: string) => page.getByRole('menuitem', { name }).press('Enter');

async function source(page: Page, name: string, rows: string) {
  const response = await page.request.post('/api/v1/series/imports', {
    headers: { 'Idempotency-Key': randomUUID() },
    multipart: {
      displayName: name, unit: 'kW', period: 'Hour', alignment: 'UTC', timestampColumn: 'time', valueColumn: 'value',
      file: { name: 'hourly.csv', mimeType: 'text/csv', buffer: Buffer.from('time,value\n' + rows) }
    }
  });
  expect(response.status()).toBe(202);
  const { statusUrl } = await response.json();
  await expect.poll(async () => (await (await page.request.get(statusUrl)).json()).status).toBe('Succeeded');
}

// Unlike click(), press() does not wait for a control to be enabled.
// Let Material move focus into the dialog and Angular update validation
// before sending Enter. Wait for the focus trap to release the sheet.
async function submitDialog(page: Page, name: string) {
  const dialog = page.getByRole('dialog');
  const submit = dialog.getByRole('button', { name, exact: true });
  await expect(submit).toBeEnabled();
  await submit.press('Enter');
  await expect(dialog).toBeHidden();
}

async function nameSheet(page: Page, action: 'Create' | 'Rename', name: string) {
  const input = page.getByRole('dialog').getByLabel('Sheet title');
  await expect(input).toBeFocused();
  await input.fill(name);
  await submitDialog(page, action + ' sheet');
}

async function submitNewSheet(page: Page, name: string) {
  await expect(button(page, 'New sheet').first()).toBeEnabled();
  await button(page, 'New sheet').first().press('Enter');
  await nameSheet(page, 'Create', name);
}

async function create(page: Page, name: string) {
  await submitNewSheet(page, name);
  await expect(titles(page).locator('option:checked')).toHaveText(name);
  await expect(titles(page)).toBeEnabled();
}

test('keyboard creation keeps the saved selection until the second sheet is acknowledged', async ({ page }) => {
  const first = 'Sources ' + randomUUID();
  const second = 'Compare ' + randomUUID();
  await page.goto('/');
  await create(page, first);
  const previous = await titles(page).inputValue();

  // Hold just this POST so the pending state is observable even on fast runners.
  const pending = Promise.withResolvers<Route>();
  await page.route('**/api/v1/sheets', route => pending.resolve(route), { times: 1 });
  await submitNewSheet(page, second);
  const route = await pending.promise;
  try {
    expect(route.request().method()).toBe('POST');
    await expect(titles(page)).toBeDisabled();
    await expect(titles(page)).toHaveValue(previous);
    await expect(button(page, 'New sheet').first()).toBeDisabled();
  } finally {
    await route.continue();
  }
  await expect(titles(page)).toBeEnabled();
  await expect(titles(page).locator('option:checked')).toHaveText(second);
  const selected = await titles(page).inputValue();
  expect(selected).not.toBe(previous);
  await page.reload();
  await expect(titles(page)).toHaveValue(selected);
  await expect(titles(page).locator('option:checked')).toHaveText(second);
});

async function add(page: Page, name: string) {
  await page.getByRole('searchbox').fill(name);
  await button(page, 'Add ' + name + ' to sheet').press('Enter');
  await expect(header(page, name)).toBeVisible();
}

test('keyboard composition, independent sheets, rename conflicts and archived history survive reload', async ({ page }) => {
  test.setTimeout(Math.max(test.info().timeout, 90000));
  const key = randomUUID().slice(0, 8);
  const a = 'Solar ' + key, b = 'Load ' + key, renamed = 'Meter ' + key;
  const first = 'Sources ' + key, second = 'Compare ' + key;
  await source(page, a, '2037-01-01T00:00:00Z,0');
  await source(page, b, '2037-01-01T00:00:00Z,8');
  await page.goto('/');
  await create(page, first);
  await add(page, a);
  const version = (await header(page, a).getAttribute('data-version'))!;
  const id = (await header(page, a).getAttribute('data-column-id'))!;
  await page.getByRole('searchbox').fill(b);
  await button(page, 'Manage ' + b).press('Enter');
  await menu(page, 'Insert at position');
  const position = page.getByRole('dialog').getByLabel('Position');
  await expect(position).toBeFocused();
  await position.press('Home');
  await submitDialog(page, 'Insert');
  const data = page.locator('.sheet tbody td');
  await expect(data).toHaveText(['8', '0']);
  await button(page, 'Options for ' + a).press('Enter');
  await menu(page, 'Move left');
  await expect(data).toHaveText(['0', '8']);
  await button(page, 'Options for ' + b).press('Enter');
  await menu(page, 'Remove column');
  await expect(data).toHaveText(['0']);
  await create(page, second);
  await expect(page.getByText('Start your calculation sheet')).toBeVisible();
  await add(page, b);
  await button(page, 'Sheet options').press('Enter');
  await menu(page, 'Rename sheet');
  await nameSheet(page, 'Rename', first);
  await expect(page.getByRole('alert')).toContainText('already in use');
  await button(page, 'Sheet options').press('Enter');
  await menu(page, 'Rename sheet');
  await nameSheet(page, 'Rename', second + ' 2');
  await expect(titles(page).locator('option:checked')).toHaveText(second + ' 2');
  await page.reload();
  await expect(data).toHaveText(['8']);
  await titles(page).selectOption({ label: first });
  await expect(header(page, a)).toHaveAttribute('data-column-id', id);
  await expect(data).toHaveText(['0']);

  await page.getByRole('searchbox').fill(a);
  await button(page, 'Manage ' + a).press('Enter');
  await menu(page, 'Rename series');
  const formulaName = await page.getByRole('dialog').locator('code').innerText();
  const displayName = page.getByRole('dialog').getByLabel('Display name');
  await expect(displayName).toBeFocused();
  await displayName.fill(b);
  await button(page, 'Rename').press('Enter');
  await expect(page.getByRole('dialog').getByRole('alert')).toContainText('already in use');
  await displayName.fill(renamed);
  await submitDialog(page, 'Rename');
  await expect(header(page, renamed)).toHaveAttribute('data-version', version);
  await button(page, 'Manage ' + renamed).press('Enter');
  await menu(page, 'Archive series');
  await expect(page.getByRole('dialog').getByRole('button', { name: 'Cancel' })).toBeFocused();
  await submitDialog(page, 'Archive');
  await expect(page.getByText('No matching series')).toBeVisible();
  await expect(header(page, renamed)).toContainText('Archived');
  await button(page, 'Sheet options').press('Enter');
  await menu(page, 'Delete sheet');
  await expect(page.getByRole('dialog').getByRole('button', { name: 'Cancel' })).toBeFocused();
  await submitDialog(page, 'Delete sheet');
  await expect(titles(page).locator('option:checked')).not.toHaveText(first);
  await expect(titles(page)).toBeEnabled();
  await page.reload();
  await page.getByRole('searchbox').fill(renamed);
  await expect(page.getByText('No matching series')).toBeVisible();
  await expect(titles(page).locator('option', { hasText: first })).toHaveCount(0);
  await page.getByLabel('Include archived').check();
  await button(page, 'Manage ' + renamed).press('Enter');
  await menu(page, 'Version history');
  await expect(page.getByRole('dialog')).toContainText(formulaName);
  await button(page, 'View v1').press('Enter');
  await expect(page.getByRole('dialog').last()).toContainText(version);
});

test('grid scrolls consecutive cursor blocks, evicts, backscrolls and shares the pinned paged snapshot', async ({ page }) => {
  test.setTimeout(Math.max(test.info().timeout, 90000));
  const key = randomUUID().slice(0, 8);
  const a = 'Import ' + key, b = 'Gaps ' + key;
  const start = Date.UTC(2039, 0, 1);
  const time = (i: number) => new Date(start + i * 3600000).toISOString();
  await source(page, a, Array.from({ length: 1201 }, (_, i) => time(i) + ',' + i).join('\n'));
  await source(page, b, time(1) + ',8');
  await page.goto('/');
  await create(page, 'Scroll ' + key);
  await add(page, a);
  await page.getByRole('searchbox').fill(b);
  const drag = button(page, 'Add ' + b + ' to sheet');
  await drag.hover();
  const target = (await header(page, a).boundingBox())!;
  await page.mouse.down();
  await page.mouse.move(target.x + 8, target.y + 12, { steps: 15 });
  await page.mouse.up();
  await expect(page.locator('.sheet tbody tr').first().locator('td')).toHaveText(['—', '0']);
  await button(page, 'Options for ' + a).press('Enter');
  await menu(page, 'Choose version');
  await submitDialog(page, 'Pin v1');
  await expect(header(page, a)).toContainText('Pinned');
  const version = (await header(page, a).getAttribute('data-version'))!;
  const cursors: string[] = [];
  page.on('request', request => {
    const url = new URL(request.url());
    if (url.pathname.endsWith('/window')) cursors.push(url.searchParams.get('cursor') ?? '');
  });
  await button(page, 'Grid').press('Enter');
  const viewport = page.locator('.ag-grid-viewport');
  const row = (index: number) => page.locator('wb-sheet-grid [row-index="' + index + '"] .number');
  await expect(row(0)).toHaveText(['—', '0']);
  await expect(row(1)).toHaveText(['8', '1']);
  await expect(header(page, a)).toHaveAttribute('data-version', version);
  await expect(page.locator('.ag-header-row .ag-grid-pinned-left-cells')).toContainText('Timestamp');
  for (let i = 200; i <= 1200; i += 200) {
    await viewport.evaluate((el, index) => el.scrollTo(0, 38 * index), i);
    await expect(row(i)).toHaveText(['—', String(i)]);
  }
  expect(cursors).toHaveLength(6);
  expect(new Set(cursors).size).toBe(6);
  expect(cursors).not.toContain('');
  expect(await page.locator('wb-sheet-grid .ag-row').count()).toBeLessThan(80);
  await viewport.evaluate(el => el.scrollTo(0, 38 * 200));
  await expect(row(200)).toHaveText(['—', '200']);
  expect(cursors.at(-1)).toBe(cursors[0]);
  await button(page, 'Table').press('Enter');
  await expect(header(page, a)).toHaveAttribute('data-version', version);
  await button(page, 'Next page').press('Enter');
  await expect(page.locator('.sheet tbody tr').first().locator('td')).toHaveText(['—', '200']);
  await page.route('**/window?*cursor=*', route => route.fulfill({ status: 410 }), { times: 1 });
  await button(page, 'Next page').press('Enter');
  await expect(page.getByRole('alert')).toContainText('expired');
  await button(page, 'Restart window').press('Enter');
  await expect(page.locator('.sheet tbody tr').first().locator('td')).toHaveText(['—', '0']);
  await expect(header(page, a)).toHaveAttribute('data-version', version);
});
