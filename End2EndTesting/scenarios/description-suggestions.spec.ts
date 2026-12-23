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
    startTime: '08:00:00', endTime: '09:00:00', calculatedHours: 1, extraHours: 0, version: 'v1',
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
  await expect(form.locator('.filters > .field > label')).toHaveText([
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
