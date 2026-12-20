import { randomUUID } from 'node:crypto';
import { expect, Page, test } from '@playwright/test';

const dialog = (page: Page) => page.getByRole('dialog');
// A derived column's status can also mention the name of its source.
const header = (page: Page, name: string) => page.getByRole('columnheader').filter({
  has: page.getByRole('button', { name: 'Options for ' + name, exact: true })
});
const refresh = (page: Page) => page.getByRole('button', { name: 'Refresh to latest' });
const publish = (page: Page) => dialog(page).getByRole('button', { name: 'Publish version' });
const save = (page: Page) => dialog(page).getByRole('button', { name: 'Save formula' });

async function menu(page: Page, name: string, action: string, index = 0) {
  await header(page, name).nth(index).getByRole('button', { name: 'Options for ' + name }).click();
  await page.getByRole('menuitem', { name: action, exact: true }).click();
}

async function csv(page: Page, rows: string) {
  await dialog(page).getByLabel('CSV file').setInputFiles({
    name: 'measurements.csv', mimeType: 'text/csv', buffer: Buffer.from('time,value\n' + rows)
  });
  await expect(dialog(page).getByLabel('Value column')).toHaveValue('value');
}

async function selectDay(page: Page, month: string) {
  await page.getByRole('button', { name: 'All dates' }).click();
  await dialog(page).getByLabel('From (inclusive)').fill(month + '-01');
  await dialog(page).getByLabel('To (exclusive)').fill(month + '-02');
  await dialog(page).getByRole('button', { name: 'Apply' }).click();
  await expect(page.getByRole('rowheader').first()).toContainText(month + '-01');
}

async function source(page: Page, month: string, rows: string) {
  const name = 'Gauge ' + randomUUID().slice(0, 8);
  await page.goto('/');
  await page.getByRole('button', { name: 'Import CSV' }).first().click();
  await csv(page, rows);
  await dialog(page).getByLabel('Series name').fill(name);
  await dialog(page).getByLabel('Unit').fill('kPa');
  await dialog(page).getByRole('button', { name: 'Import series' }).click();
  await page.getByRole('button', { name: 'Add ' + name + ' to sheet' }).click();
  await expect(header(page, name)).toHaveAttribute('data-version', /.+/);
  await selectDay(page, month);
  return name;
}

async function prepareUpdate(page: Page, name: string, operation: string, rows?: string) {
  await menu(page, name, 'Update source');
  await dialog(page).getByLabel('Operation').selectOption(operation);
  if (rows) await csv(page, rows);
}

async function formula(page: Page, input: string) {
  const name = 'twice_' + randomUUID().slice(0, 8);
  await page.getByRole('button', { name: 'New formula' }).click();
  await dialog(page).getByLabel('Series name').fill(name);
  await dialog(page).getByLabel('Formula name').fill(name);
  await dialog(page).getByLabel('Search series').fill(input);
  await dialog(page).getByRole('button', { name: 'Insert ' + input }).click();
  const expression = dialog(page).getByLabel('Expression');
  const reference = await expression.inputValue();
  await expression.fill(reference + ' * 2');
  await save(page).click();
  const result = header(page, name);
  await expect(result).toContainText('Follow Current');
  if (!(await result.getAttribute('data-version'))) await refresh(page).click();
  await expect(result).toHaveAttribute('data-version', /.+/);
  return { name, reference };
}

test('source edits validate the base, preserve history and restore into a new version', async ({ page }) => {
  test.setTimeout(60000);
  const a = '2050-01-01T00:00:00Z';
  const b = '2050-01-01T01:00:00Z';
  const c = '2050-01-01T02:00:00Z';
  const name = await source(page, '2050-01', a + ',10\n' + b + ',20');
  const column = header(page, name);
  const initial = await column.getAttribute('data-version');
  const cells = page.locator('.sheet tbody td:last-child:not(:has(.gap))');
  await prepareUpdate(page, name, 'Append', b + ',99');
  await publish(page).click();
  await expect(dialog(page).getByRole('alert')).toContainText(/after the last point/i);
  await dialog(page).getByRole('button', { name: 'Cancel' }).click();
  await page.reload();
  await expect(column).toHaveAttribute('data-version', initial!);
  await selectDay(page, '2050-01');
  await expect(cells).toHaveText(['10', '20']);

  const stale = await page.context().newPage();
  await stale.goto('/');
  await prepareUpdate(stale, name, 'Replacement', a + ',99');
  await prepareUpdate(page, name, 'Append', c + ',30');
  await publish(page).click();
  await refresh(page).click();
  await expect(cells).toHaveText(['10', '20', '30']);
  await publish(stale).click();
  await expect(dialog(stale).getByRole('alert')).toContainText('The source changed elsewhere');
  await expect(publish(stale)).toBeDisabled();
  await dialog(stale).getByRole('button', { name: 'Load current version for review' }).click();
  await expect(dialog(stale)).toContainText((await column.getAttribute('data-version'))!);
  await expect(dialog(stale).getByLabel('Operation')).toHaveValue('Replacement');
  await expect(publish(stale)).toBeEnabled();
  await stale.close();

  await prepareUpdate(page, name, 'Correction', a + ',\n' + b + ',0');
  await publish(page).click();
  await refresh(page).click();
  await expect(cells).toHaveText(['0', '30']);
  await prepareUpdate(page, name, 'Replacement', a + ',17');
  await publish(page).click();
  await refresh(page).click();
  await expect(cells).toHaveText(['17']);
  const replacement = await column.getAttribute('data-version');
  await prepareUpdate(page, name, 'Replacement', a + ',17');
  await publish(page).click();
  await expect(page.getByText('No change to the source')).toBeVisible();
  await expect(refresh(page)).toBeHidden();

  await prepareUpdate(page, name, 'Restore');
  await dialog(page).getByRole('button', { name: 'Restore v1', exact: true }).click();
  await publish(page).click();
  await refresh(page).click();
  await expect(cells).toHaveText(['10', '20']);
  const restored = await column.getAttribute('data-version');
  expect(restored).not.toBe(initial);
  await menu(page, name, 'View origin');
  const origin = dialog(page);
  await expect(origin).toContainText(restored!);
  await expect(origin).toContainText('Restore');
  await origin.getByRole('button', { name: 'Predecessor' }).click();
  await expect(origin).toContainText('Replacement');
  await expect(origin).toContainText(replacement!);
  await origin.getByRole('button', { name: 'Back' }).click();
  await origin.getByRole('button', { name: 'Restored from' }).click();
  await expect(origin).toContainText('Initial');
  await expect(origin).toContainText(initial!);
  await origin.getByRole('button', { name: 'Close' }).click();

  // A failed append and an identical replacement must not consume revisions.
  await prepareUpdate(page, name, 'Append', c + ',45');
  await publish(page).click();
  await refresh(page).click();
  await expect(cells).toHaveText(['10', '20', '45']);
  await menu(page, name, 'Choose version');
  await expect(dialog(page).getByRole('button', { name: /^Pin v/ })).toHaveText([
    'Pin v6', 'Pin v5', 'Pin v4', 'Pin v3', 'Pin v2'
  ]);
  await dialog(page).getByRole('button', { name: 'Next versions' }).click();
  await dialog(page).getByRole('button', { name: 'Pin v1', exact: true }).click();
  await expect(column).toHaveAttribute('data-version', initial!);
  await expect(cells).toHaveText(['10', '20']);
  await menu(page, name, 'Choose version');
  await dialog(page).getByRole('button', { name: 'Follow Current' }).click();
  await expect(cells).toHaveText(['10', '20', '45']);
});

test('paging holds a snapshot across propagation, refresh and reload preserve the pinned lineage', async ({ page }) => {
  test.setTimeout(60000);
  const at = (i: number) => '2050-02-01T00:00:00.' + (123456 + i) + 'Z';
  const name = await source(page, '2050-02', Array.from({ length: 201 }, (_, i) => at(i) + ',' + i).join('\n'));
  const original = await header(page, name).getAttribute('data-version');
  const { name: intermediate, reference } = await formula(page, name);
  const input = header(page, intermediate);
  const originalInput = await input.getAttribute('data-version');
  const { name: result } = await formula(page, intermediate);
  const columns = header(page, result);
  const calculated = await columns.getAttribute('data-version');
  await page.getByRole('button', { name: 'Add ' + result + ' to sheet' }).click();
  await expect(columns).toHaveCount(2);
  await menu(page, result, 'Choose version', 1);
  await dialog(page).getByRole('button', { name: 'Pin v1', exact: true }).click();
  await expect(columns.last()).toContainText('Pinned');

  const rows = page.locator('.sheet tbody tr');
  const firstRow = rows.first().locator('td:nth-last-child(-n+4)');
  await expect(firstRow).toHaveText(['0', '0', '0', '0']);
  await prepareUpdate(page, name, 'Correction', at(0) + ',5\n' + at(200) + ',7');
  await publish(page).click();
  await expect(columns.first().locator('.freshness')).toHaveText(/Current\s*·\s*Showing earlier values/, { timeout: 15000 });
  await expect(firstRow).toHaveText(['0', '0', '0', '0']);
  await page.getByRole('button', { name: 'Next page' }).click();
  await expect(rows).toHaveCount(1);
  await expect(firstRow).toHaveText(['200', '400', '800', '800']);
  await expect(header(page, name)).toHaveAttribute('data-version', original!);
  await expect(input).toHaveAttribute('data-version', originalInput!);
  await expect(columns.first()).toHaveAttribute('data-version', calculated!);
  await refresh(page).click();
  await expect(firstRow).toHaveText(['5', '10', '20', '0']);
  const updated = await header(page, name).getAttribute('data-version');
  const updatedInput = await input.getAttribute('data-version');
  const recalculated = await columns.first().getAttribute('data-version');
  expect(updated).not.toBe(original);
  expect(updatedInput).not.toBe(originalInput);
  expect(recalculated).not.toBe(calculated);
  await expect(columns.last()).toHaveAttribute('data-version', calculated!);
  await expect(refresh(page)).toBeHidden();

  await page.reload();
  await selectDay(page, '2050-02');
  await expect(columns.first()).toContainText('Follow Current');
  await expect(columns.first()).toHaveAttribute('data-version', recalculated!);
  await expect(columns.last()).toContainText('Pinned');
  await expect(columns.last()).toHaveAttribute('data-version', calculated!);
  await page.getByRole('button', { name: 'Next page' }).click();
  await expect(firstRow).toHaveText(['7', '14', '28', '800']);
  for (const [index, inputVersion, version, operation] of [
    [0, updatedInput, updated, 'Correction'], [1, originalInput, original, 'Initial']
  ] as const) {
    await menu(page, result, 'View origin', index);
    await expect(dialog(page)).toContainText(intermediate + ' * 2');
    await expect(dialog(page)).toContainText(/Formula revision [0-9a-f-]{36}/);
    await expect(dialog(page)).toContainText('Evaluator 1');
    await dialog(page).getByRole('button', { name: 'View input ' + intermediate }).click();
    await expect(dialog(page)).toContainText(reference + ' * 2');
    await expect(dialog(page)).toContainText(inputVersion!);
    await dialog(page).getByRole('button', { name: 'View input ' + reference }).click();
    await expect(dialog(page)).toContainText(operation);
    await expect(dialog(page)).toContainText(version!);
    await dialog(page).getByRole('button', { name: 'Close' }).click();
  }
});

test('a stale tab can compare and reapply its formula draft and layout change', async ({ page }) => {
  const sourceName = await source(page, '2050-03', '2050-03-01T00:00:00Z,8');
  const { name, reference } = await formula(page, sourceName);
  const other = await page.context().newPage();
  await other.goto('/');
  await menu(page, name, 'Edit formula');
  const expression = dialog(page).getByLabel('Expression');
  const draft = reference + ' * 4';
  const winner = reference + ' * 3';
  await expression.fill(draft);
  await menu(other, name, 'Edit formula');
  await dialog(other).getByLabel('Expression').fill(winner);
  await save(other).click();
  await expect(dialog(other)).toBeHidden();
  await save(page).click();
  await expect(dialog(page).getByRole('alert')).toContainText(winner);
  await expect(expression).toHaveValue(draft);
  await expect(save(page)).toBeDisabled();
  await dialog(page).getByRole('button', { name: 'Keep draft for next save' }).click();
  await save(page).click();
  await expect(dialog(page)).toBeHidden();

  await menu(other, sourceName, 'Choose version');
  await dialog(other).getByRole('button', { name: 'Pin v1', exact: true }).click();
  await expect(header(other, sourceName)).toContainText('Pinned');
  await other.close();
  await menu(page, name, 'Move left');
  await expect(page.getByRole('alert')).toContainText('sheet changed elsewhere');
  await expect(header(page, sourceName)).toContainText('Pinned');
  const last = page.getByRole('columnheader').last();
  await expect(last).toContainText(name);
  await page.getByRole('button', { name: 'Reapply change' }).click();
  await expect(last).toContainText(sourceName);

  await page.reload();
  await expect(last).toContainText(sourceName);
  await expect(last).toContainText('Pinned');
  await menu(page, name, 'Edit formula');
  await expect(expression).toHaveValue(draft);
});
