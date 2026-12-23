import { expect, test } from '@playwright/test';
import type { User } from '../../vykaz-prace-client/src/api';

test('worker can upload, view and remove their profile photo', async ({ page }) => {
  const worker: User = {
    id: 'worker-photo', username: 'worker-photo', displayName: 'Žofie Šťastná', role: 'Worker', active: true,
  };
  const png = Buffer.from(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADUlEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC',
    'base64',
  );
  let hasPhoto = false;
  await page.route('**/api/**', async route => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.pathname === '/api/auth/me') {
      await route.fulfill({ json: worker });
    } else if (url.pathname === '/api/auth/csrf') {
      await route.fulfill({ json: { token: 'test-token' } });
    } else if (url.pathname === '/api/auth/photo' && request.method() === 'GET') {
      if (hasPhoto) await route.fulfill({ status: 200, contentType: 'image/png', body: png });
      else await route.fulfill({ status: 404 });
    } else if (url.pathname === '/api/auth/photo' && request.method() === 'PUT') {
      expect(request.headers()['content-type']).toContain('multipart/form-data');
      hasPhoto = true;
      await route.fulfill({ status: 204 });
    } else if (url.pathname === '/api/auth/photo' && request.method() === 'DELETE') {
      hasPhoto = false;
      await route.fulfill({ status: 204 });
    } else if (url.pathname === '/api/customers') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/orders') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/non-billable') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/') {
      await route.fulfill({ json: {
        items: [], count: 0, page: 1, pageSize: 100, totalHours: 0,
        customerSummaries: [], dailyWorkSummaries: [],
      } });
    } else {
      throw new Error(`Unexpected API request: ${request.method()} ${url.pathname}`);
    }
  });

  await page.goto('/');
  await page.getByRole('button', { name: 'Můj účet', exact: true }).click();
  await expect(page.getByText('Ž', { exact: true })).toBeVisible();
  await page.getByLabel('Vybrat fotografii').setInputFiles({
    name: 'profil.png', mimeType: 'image/png', buffer: png,
  });
  const photo = page.getByRole('img', { name: 'Profilová fotografie uživatele Žofie Šťastná' });
  await expect(photo).toHaveCount(2);
  await expect(photo.first()).toHaveJSProperty('naturalWidth', 1);
  await expect(photo.last()).toHaveJSProperty('naturalWidth', 1);
  await expect(page.getByText('Profilová fotografie byla uložena.')).toBeVisible();

  await page.reload();
  await page.getByRole('button', { name: 'Můj účet', exact: true }).click();
  const restoredPhoto = page.getByRole('img', { name: 'Profilová fotografie uživatele Žofie Šťastná' });
  await expect(restoredPhoto).toHaveCount(2);
  await expect(restoredPhoto.first()).toHaveJSProperty('naturalWidth', 1);
  await expect(restoredPhoto.last()).toHaveJSProperty('naturalWidth', 1);

  await page.getByRole('button', { name: 'Odebrat fotografii', exact: true }).click();
  await expect(page.getByText('Ž', { exact: true })).toBeVisible();
  await expect(restoredPhoto).toHaveCount(0);
});
