import { expect, test } from '@playwright/test';
import type { Entry, User } from '../../vykaz-prace-client/src/api';

test('keeps an exact description available when suggestion loading fails', async ({ page }) => {
  const actor: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník', role: 'Worker', active: true,
  };
  const item: Entry = {
    id: 'entry-1', userId: actor.id, userName: actor.displayName,
    customerId: 'customer-1', customerName: 'Zákazník', customerAlias: 'M', customerActive: true,
    date: new Date().toISOString().slice(0, 10), description: 'Marketplace', hours: 1,
    startTime: '08:00:00', endTime: '09:00:00', calculatedHours: 1, extraHours: 0, isNonBillable: false, version: 'v1',
  };
  let failSuggestions = true;

  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') {
      await route.fulfill({ json: actor });
    } else if (url.pathname === '/api/auth/photo' || url.pathname === '/api/auth/csrf') {
      if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
      else await route.fulfill({ json: { token: 'test-token' } });
    } else if (url.pathname === '/api/customers') {
      await route.fulfill({ json: [{
        id: item.customerId, name: item.customerName, officialName: null,
        alias: item.customerAlias, active: true,
      }] });
    } else if (url.pathname === '/api/orders') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/description-suggestions') {
      if (failSuggestions) await route.abort('failed');
      else await route.fulfill({ json: ['Marketplace'] });
    } else if (url.pathname === '/api/entries/non-billable') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/') {
      await route.fulfill({ json: {
        items: [item], count: 1, page: 1, pageSize: 1, totalHours: item.hours,
        customerSummaries: [], dailyWorkSummaries: [],
      } });
    } else {
      throw new Error(`Unexpected API request: ${url.pathname}`);
    }
  });

  await page.goto('/');
  await page.getByRole('button', { name: '+ Přidat práci', exact: true }).click();
  const form = page.locator('.entry-form');
  await expect(form.locator('.filters .field > label')).toHaveText([
    'Datum práce', 'Zákazník', 'Od', 'Do', 'Odpracované hodiny', 'Extra hodiny', 'Celkem',
  ]);
  const description = form.getByLabel('Popis vykonané práce');
  await description.fill('Marketplace');

  await expect(form.getByRole('option', { name: 'Marketplace', exact: true })).toBeVisible();
  const status = form.locator('.suggestion-status');
  await expect(status).toContainText(
    'Zobrazuji návrhy z aktuálního přehledu. Načtení novější historie se nepodařilo.',
  );

  failSuggestions = false;
  await form.getByRole('button', { name: 'Zkusit znovu', exact: true }).click();
  await expect(status).toHaveCount(0);
});

test('marks an estimate and later returns it to the report', async ({ page }) => {
  await page.setViewportSize({ width: 1600, height: 900 });
  await page.clock.setFixedTime(new Date('2025-01-15T12:00:00Z'));
  const actor: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník', role: 'Worker', active: true,
  };
  const customer = { id: 'customer-1', name: 'Zákazník', alias: 'M', officialName: null, active: true };
  let entry: Entry | null = null;
  await page.route('**/api/**', async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.pathname === '/api/auth/me') await route.fulfill({ json: actor });
    else if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
    else if (url.pathname === '/api/auth/csrf') await route.fulfill({ json: { token: 'test-token' } });
    else if (url.pathname === '/api/customers') await route.fulfill({ json: [customer] });
    else if (url.pathname === '/api/entries/description-suggestions') await route.fulfill({ json: [] });
    else if (url.pathname === '/api/entries/non-billable')
      await route.fulfill({ json: entry?.isNonBillable ? [entry] : [] });
    else if ((url.pathname === '/api/entries/' && request.method() === 'POST') ||
      (url.pathname === '/api/entries/entry-1' && request.method() === 'PUT')) {
      const input = request.postDataJSON() as {
        date: string; description: string; startTime: string; endTime: string;
        extraHours: number; isNonBillable: boolean;
      };
      entry = {
        id: 'entry-1', userId: actor.id, userName: actor.displayName, customerId: customer.id,
        customerName: customer.name, customerAlias: customer.alias, customerActive: true,
        date: input.date, description: input.description, hours: 1, calculatedHours: 1,
        startTime: input.startTime, endTime: input.endTime, extraHours: input.extraHours,
        isNonBillable: input.isNonBillable, version: 'v1',
      };
      await route.fulfill(request.method() === 'POST' ? { status: 201, json: { id: entry.id } } : { status: 204 });
    } else if (url.pathname === '/api/entries/') {
      const from = url.searchParams.get('from');
      const to = url.searchParams.get('to');
      const items = entry && (!from || entry.date >= from) && (!to || entry.date <= to) &&
        (!entry.isNonBillable || url.searchParams.get('includeNonBillable') === 'true') ? [entry] : [];
      await route.fulfill({ json: { items, count: items.length, page: 1, pageSize: items.length,
        totalHours: items.filter(item => !item.isNonBillable).length, customerSummaries: [],
        dailyWorkSummaries: items.map(item => ({
          date: item.date, userId: item.userId, userName: item.userName, hours: item.isNonBillable ? 0 : item.hours,
        })) } });
    } else throw new Error(`Unexpected API request: ${url.pathname}`);
  });

  await page.goto('/');
  await page.getByRole('button', { name: '+ Přidat práci', exact: true }).click();
  const form = page.locator('.entry-form');
  const checkbox = form.getByLabel('Nefakturovat');
  await expect(checkbox).not.toBeChecked();
  const checkboxBox = await checkbox.boundingBox();
  const dateBox = await form.getByLabel('Datum práce').boundingBox();
  const customerBox = await form.getByLabel('Zákazník').boundingBox();
  expect(checkboxBox!.x).toBeLessThan(dateBox!.x);
  expect(dateBox!.x + dateBox!.width).toBeLessThanOrEqual(customerBox!.x);
  await checkbox.check();
  await form.getByLabel('Zákazník').selectOption(customer.id);
  await form.getByLabel('Od', { exact: true }).fill('08:00');
  await form.getByLabel('Do', { exact: true }).fill('09:00');
  await form.getByLabel('Popis vykonané práce').fill('Nacenění');
  await form.getByRole('button', { name: 'Uložit záznam' }).click();
  const warning = page.locator('.non-billable-warning');
  await expect(warning).toContainText('Máte 1 nevykázanou položku');
  await expect(page.locator('.daily-hours-indicator')).toContainText('0 / 24 h');
  await expect(page.locator('.date-group-toggle .non-billable-day-flag')).toBeVisible();
  await page.locator('.date-group-toggle').click();
  const estimateRow = page.locator('tr').filter({ hasText: 'Nacenění' });
  await expect(estimateRow).toHaveClass(/non-billable-row/);
  await expect(estimateRow).toContainText('Nefakturovat – nezapočítává se');
  await page.clock.setFixedTime(new Date('2025-03-15T12:00:00Z'));
  await page.reload();
  await expect(warning).toContainText('Máte 1 nevykázanou položku');
  await warning.locator('summary').click();
  await expect(warning).toContainText('Nacenění');
  await warning.getByRole('button', { name: 'Upravit' }).click();
  await expect(form.getByLabel('Nefakturovat')).toBeChecked();
  await form.getByLabel('Nefakturovat').uncheck();
  await form.getByRole('button', { name: 'Uložit záznam' }).click();
  await expect(warning).toHaveCount(0);
  await page.clock.setFixedTime(new Date('2025-01-15T12:00:00Z'));
  await page.reload();
  await expect(page.locator('.date-group-toggle .non-billable-day-flag')).toHaveCount(0);
  await page.locator('.date-group-toggle').click();
  await expect(estimateRow).not.toHaveClass(/non-billable-row/);
  await expect(page.locator('.daily-hours-indicator')).toContainText('1 / 24 h');
  await estimateRow.getByRole('button', { name: 'Upravit řádek' }).click();
  await expect(estimateRow.getByLabel('Nefakturovat')).not.toBeChecked();
});
