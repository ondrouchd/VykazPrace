import { expect, test } from '@playwright/test';
import type { Entry, User } from '../../vykaz-prace-client/src/api';

test('marks collapsed days containing non-billable entries in both views', async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-11-20T12:00:00Z'));
  const worker: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník', role: 'Worker', active: true,
  };
  const common = {
    userId: worker.id, userName: worker.displayName, customerId: 'customer',
    customerName: 'Zákazník', customerAlias: 'G', customerActive: true,
    startTime: '08:00:00', endTime: '09:00:00', calculatedHours: 1, extraHours: 0, hours: 1,
  };
  const items: Entry[] = [
    { ...common, id: 'mixed-work', version: '1', date: '2026-11-16',
      description: 'Práce', isNonBillable: false },
    { ...common, id: 'mixed-estimate', version: '2', date: '2026-11-16',
      customerId: 'other', customerAlias: 'F', description: 'Estimace', isNonBillable: true },
    { ...common, id: 'mixed-estimate-2', version: '5', date: '2026-11-16', hours: 0.25,
      customerId: 'third', customerAlias: 'H', description: 'Další estimace', isNonBillable: true },
    { ...common, id: 'estimate-only', version: '3', date: '2026-11-17',
      customerId: 'other', customerAlias: 'F', description: 'Jen estimace', isNonBillable: true },
    { ...common, id: 'work-only', version: '4', date: '2026-11-18',
      description: 'Jen práce', isNonBillable: false },
  ];
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') await route.fulfill({ json: worker });
    else if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
    else if (url.pathname === '/api/customers') await route.fulfill({ json: [
      { id: 'customer', name: 'Zákazník', alias: 'G', officialName: null, active: true },
      { id: 'other', name: 'Jiný zákazník', alias: 'F', officialName: null, active: true },
      { id: 'third', name: 'Další zákazník', alias: 'H', officialName: null, active: true },
    ] });
    else if (url.pathname === '/api/entries/non-billable')
      await route.fulfill({ json: items.filter(item => item.isNonBillable) });
    else if (url.pathname === '/api/entries/') {
      const customerId = url.searchParams.get('customerId');
      const visible = items.filter(item => (!customerId || item.customerId === customerId) &&
        (url.searchParams.get('includeNonBillable') === 'true' || !item.isNonBillable));
      await route.fulfill({ json: {
        items: visible, count: visible.length, page: 1, pageSize: visible.length,
        totalHours: visible.filter(item => !item.isNonBillable).length,
        customerSummaries: [], dailyWorkSummaries: [],
      } });
    } else throw new Error(`Unexpected API request: ${url.pathname}`);
  });

  await page.goto('/');
  const day = (date: string) => page.locator('.date-group-toggle').filter({ hasText: date });
  const mixed = day('16. 11. 2026');
  const estimateOnly = day('17. 11. 2026');
  const workOnly = day('18. 11. 2026');
  const expectFlagBeforeProjects = async () => {
    const flag = await mixed.locator('.non-billable-day-flag').boundingBox();
    const project = await mixed.locator('.daily-customer-summaries .daily-customer-summary').first().boundingBox();
    expect(flag).not.toBeNull();
    expect(project).not.toBeNull();
    expect(flag!.x + flag!.width).toBeLessThanOrEqual(project!.x);
  };
  const warningColor = await page.locator('.non-billable-warning').evaluate(element => getComputedStyle(element).color);
  for (const flagged of [mixed, estimateOnly]) {
    await expect(flagged).toHaveAttribute('aria-expanded', 'false');
    await expect(flagged).toHaveAccessibleName(/obsahuje nevykázané položky/);
    await expect(flagged.locator('.non-billable-day-flag')).toHaveCSS('color', warningColor);
  }
  await expect(mixed.locator('.non-billable-day-flag')).toHaveText('Obsahuje nevykázané položky - 1,25 h');
  await expect(mixed).toHaveAccessibleName(/obsahuje nevykázané položky, nevykázané hodiny: 1,25/);
  await expect(estimateOnly.locator('.non-billable-day-flag')).toHaveText('Obsahuje nevykázané položky - 1 h');
  await expectFlagBeforeProjects();
  await expect(workOnly.locator('.non-billable-day-flag')).toHaveCount(0);
  await mixed.click();
  await expect(mixed.locator('.non-billable-day-flag')).toBeVisible();
  await page.getByRole('button', { name: 'Podle týdnů', exact: true }).click();
  await expect(mixed.locator('.non-billable-day-flag')).toBeVisible();
  await expectFlagBeforeProjects();
  await expect(mixed.locator('.non-billable-day-flag')).toHaveText('Obsahuje nevykázané položky - 1,25 h');
  await expect(estimateOnly.locator('.non-billable-day-flag')).toBeVisible();
  await expect(workOnly.locator('.non-billable-day-flag')).toHaveCount(0);
  await page.getByLabel('Zákazník', { exact: true }).selectOption('other');
  await expect(mixed.locator('.non-billable-day-flag')).toHaveText('Obsahuje nevykázané položky - 1 h');
  await page.getByLabel('Zákazník', { exact: true }).selectOption('customer');
  await expect(mixed.locator('.non-billable-day-flag')).toHaveCount(0);
  await expect(estimateOnly).toHaveCount(0);
});

test('highlights estimates without counting them in day and week totals', async ({ page }) => {
  const worker: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník Jedna', role: 'Worker', active: true,
  };
  const common = {
    userId: worker.id, userName: worker.displayName, customerId: 'customer',
    customerName: 'Zákazník', customerAlias: 'G', customerActive: true, date: '2026-11-16',
    startTime: '08:00:00', endTime: '09:00:00', calculatedHours: 1, extraHours: 0,
  };
  const items: Entry[] = [
    { ...common, id: 'work', version: 'work', description: 'Běžná práce', hours: 1, isNonBillable: false },
    { ...common, id: 'estimate', version: 'estimate', description: 'Nacenění', hours: 3, isNonBillable: true },
    { ...common, id: 'other', version: 'other', customerId: 'other', customerAlias: 'F',
      description: 'Další estimace', hours: 2, isNonBillable: true },
  ];
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') await route.fulfill({ json: worker });
    else if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
    else if (url.pathname === '/api/customers') await route.fulfill({ json: [
      { id: 'customer', name: 'Zákazník', alias: 'G', officialName: null, active: true },
      { id: 'other', name: 'Jiný zákazník', alias: 'F', officialName: null, active: true },
    ] });
    else if (url.pathname === '/api/entries/non-billable')
      await route.fulfill({ json: items.filter(item => item.isNonBillable) });
    else if (url.pathname === '/api/entries/') {
      const visible = url.searchParams.get('includeNonBillable') === 'true'
        ? items : items.filter(item => !item.isNonBillable);
      await route.fulfill({ json: {
        items: visible, count: visible.length, page: 1, pageSize: visible.length, totalHours: 1,
        customerSummaries: [
          { customerId: 'customer', alias: 'G', name: 'Zákazník', totalHours: 1,
            count: visible.filter(item => item.customerId === 'customer').length },
          ...(visible.length === items.length
            ? [{ customerId: 'other', alias: 'F', name: 'Jiný zákazník', totalHours: 0, count: 1 }] : []),
        ],
        dailyWorkSummaries: [{ date: '2026-11-16', userId: worker.id, userName: worker.displayName, hours: 1 }],
      } });
    } else throw new Error(`Unexpected API request: ${url.pathname}`);
  });
  await page.goto('/');
  await expect(page.locator('.stat').first().locator('strong').first()).toContainText('1');
  await expect(page.locator('.month-group-toggle')).toContainText('Celkem v měsíci: 1 h');
  const day = page.locator('.date-group-toggle');
  await expect(day.locator('.daily-customer-summaries')).toHaveText('G – 1 h');
  await expect(day.locator('.non-billable-day-flag')).toHaveText('Obsahuje nevykázané položky - 5 h');
  await expect(day.locator('.daily-hours-indicator')).toContainText('1 / 24 h');
  await expect(day.locator('.date-group-count')).toContainText('3 záznamy');
  await day.click();
  const estimate = page.locator('tr').filter({ hasText: 'Nacenění' });
  const work = page.locator('tr').filter({ hasText: 'Běžná práce' });
  await expect(estimate).toHaveClass(/non-billable-row/);
  await expect(estimate).toContainText('Nefakturovat – nezapočítává se');
  const estimateColor = await estimate.locator('td').first().evaluate(element => getComputedStyle(element).backgroundColor);
  const workColor = await work.locator('td').first().evaluate(element => getComputedStyle(element).backgroundColor);
  expect(estimateColor).not.toBe(workColor);
  await page.getByRole('button', { name: 'Podle týdnů', exact: true }).click();
  const week = page.locator('.week-group-row');
  await expect(week).toContainText('Celkem v týdnu: 1 h');
  await expect(week.locator('.daily-customer-summary')).toHaveText(['G – 1 h']);
  await expect(page.locator('tr').filter({ hasText: 'Nacenění' })).toHaveClass(/non-billable-row/);
});

for (const role of ['Worker', 'Controller'] as const) {
  test(`overview controls and compact rows for ${role}`, async ({ page }) => {
    const workers: User[] = [{ id: 'worker-1', username: 'worker', displayName: 'Pracovník Jedna', role: 'Worker', active: true }];
    const actor = role === 'Worker' ? workers[0]
      : { id: 'controller', username: 'controller', displayName: 'Kontrolor', role, active: true };
    const items: Entry[] = [
      { id: 'late', date: '2026-11-16', startTime: '16:00:00', endTime: '17:00:00', description: 'Pozdní práce' },
      { id: 'early', date: '2026-11-16', startTime: '08:00:00', endTime: '09:00:00', description: 'Ranní práce' },
      { id: 'older', date: '2026-10-31', startTime: null, endTime: null, description: 'Starší práce' },
    ].map(entry => ({
      ...entry, userId: workers[0].id, userName: workers[0].displayName,
      customerId: 'customer', customerName: 'Český zákazník', customerAlias: 'G',
      customerActive: true, hours: role === 'Worker' && entry.id === 'early' ? 6.5 : 1,
      calculatedHours: 1, extraHours: 0, isNonBillable: false, version: entry.id,
      workOrderId: entry.id === 'early' ? 'existing-order' : null,
    }));
    await page.route('**/api/**', async route => {
      const url = new URL(route.request().url());
      let body: unknown;
      if (url.pathname === '/api/auth/me') body = actor;
      else if (url.pathname === '/api/auth/photo' && route.request().method() === 'GET') {
        await route.fulfill({ status: 404 });
        return;
      }
      else if (url.pathname === '/api/auth/csrf') body = { token: 'test-token' };
      else if (url.pathname === '/api/customers') body = [
        { id: 'customer', name: 'Český zákazník', alias: 'G', officialName: null, active: true },
      ];
      else if (url.pathname === '/api/orders') body = [];
      else if (url.pathname === '/api/entries/non-billable') body = [];
      else if (url.pathname === '/api/controller/workers') body = workers;
      else if (url.pathname === '/api/entries/') body = {
        items, count: items.length, page: 1, pageSize: 100, totalHours: 3, customerSummaries: [],
        dailyWorkSummaries: [
          { date: '2026-11-16', userId: workers[0].id, userName: workers[0].displayName,
            hours: items.filter(entry => entry.date === '2026-11-16').reduce((sum, entry) => sum + entry.hours, 0) },
          { date: '2026-10-31', userId: workers[0].id, userName: workers[0].displayName,
            hours: items.filter(entry => entry.date === '2026-10-31').reduce((sum, entry) => sum + entry.hours, 0) },
        ],
      };
      else if (route.request().method() === 'PUT' && url.pathname.startsWith('/api/entries/')) {
        const index = items.findIndex(entry => url.pathname === `/api/entries/${entry.id}` ||
          url.pathname === `/api/entries/${entry.id}/controller-time` ||
          url.pathname === `/api/entries/${entry.id}/extra`);
        if (index < 0) throw new Error(`Unknown entry update: ${url.pathname}`);
        const input = route.request().postDataJSON() as {
          date?: string; description?: string; startTime: string; endTime: string;
          extraHours?: number; customerId?: string; workOrderId?: string | null;
        };
        if (role === 'Worker' && url.pathname === '/api/entries/early')
          expect(input.workOrderId).toBe('existing-order');
        if (url.pathname.endsWith('/extra')) {
          const extra = input.extraHours!;
          items[index] = { ...items[index], extraHours: extra,
            hours: items[index].hours - items[index].extraHours + extra,
            version: `${items[index].version}-extra` };
        } else {
          const duration = (time: string) => {
            const [hour, minute] = time.split(':').map(Number);
            return hour * 60 + minute;
          };
          const worked = Math.round((duration(input.endTime) - duration(input.startTime)) / 60 * 100) / 100;
          const extra = input.extraHours ?? items[index].extraHours;
          items[index] = {
            ...items[index], date: input.date ?? items[index].date,
            description: input.description ?? items[index].description,
            customerId: input.customerId ?? items[index].customerId,
            startTime: `${input.startTime}:00`, endTime: `${input.endTime}:00`,
            calculatedHours: worked, extraHours: extra, hours: worked + extra,
            version: `${items[index].version}-updated`,
          };
        }
        await route.fulfill({ status: 204 });
        return;
      }
      else throw new Error(`Unexpected API request: ${url.pathname}`);
      await route.fulfill({ json: body });
    });
    await page.goto('/');
    const groups = page.locator('.date-group-toggle');
    await expect(groups).toHaveCount(2);
    await expect(groups.first()).toContainText('16. 11. 2026');
    const monthHeaders = page.locator('.month-group-row');
    await expect(monthHeaders).toHaveCount(2);
    await expect(monthHeaders.nth(0)).toContainText('Listopad 2026');
    await expect(monthHeaders.nth(0)).toContainText(`Celkem v měsíci: ${role === 'Worker' ? '7,5' : '2'} h`);
    await expect(monthHeaders.nth(1)).toContainText('Říjen 2026');
    await expect(monthHeaders.nth(1)).toContainText('Celkem v měsíci: 1 h');
    const novemberToggle = page.getByRole('button', { name: 'Sbalit měsíc Listopad 2026', exact: true });
    const octoberToggle = page.getByRole('button', { name: 'Sbalit měsíc Říjen 2026', exact: true });
    await expect(novemberToggle).toHaveAttribute('aria-expanded', 'true');
    await octoberToggle.click();
    await expect(page.getByRole('button', { name: 'Rozbalit měsíc Říjen 2026', exact: true })).toHaveAttribute('aria-expanded', 'false');
    await expect(page.getByRole('button', { name: /záznamy za 31\. 10\. 2026/ })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /záznamy za 16\. 11\. 2026/ })).toBeVisible();
    const sortToAscending = page.waitForRequest(request =>
      new URL(request.url()).searchParams.get('dateDirection') === 'asc');
    await page.getByRole('button', { name: 'Datum: od nejnovějšího. Seřadit od nejstaršího', exact: true }).click();
    await sortToAscending;
    await expect(monthHeaders.nth(0)).toContainText('Říjen 2026');
    await expect(monthHeaders.nth(1)).toContainText('Listopad 2026');
    await expect(page.getByRole('button', { name: 'Rozbalit měsíc Říjen 2026', exact: true })).toHaveAttribute('aria-expanded', 'false');
    const sortToDescending = page.waitForRequest(request =>
      new URL(request.url()).searchParams.get('dateDirection') === 'desc');
    await page.getByRole('button', { name: 'Datum: od nejstaršího. Seřadit od nejnovějšího', exact: true }).click();
    await sortToDescending;
    await expect(monthHeaders.nth(0)).toContainText('Listopad 2026');
    await expect(monthHeaders.nth(1)).toContainText('Říjen 2026');
    const expandAll = page.getByRole('button', { name: 'Rozbalit všechny dny na této stránce', exact: true });
    await expect(expandAll).toHaveAttribute('aria-expanded', 'false');
    await expandAll.click();
    const rows = page.locator('tbody tr:has(td.description)');
    await expect(rows).toHaveCount(3);
    await expect(page.getByRole('button', { name: 'Sbalit měsíc Říjen 2026', exact: true })).toHaveAttribute('aria-expanded', 'true');
    await page.getByRole('button', { name: 'Sbalit měsíc Říjen 2026', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Rozbalit všechny dny na této stránce', exact: true })).toBeVisible();
    await page.getByRole('button', { name: 'Rozbalit všechny dny na této stránce', exact: true }).click();
    await expect(rows).toHaveCount(3);
    await page.getByRole('button', { name: 'Sbalit všechny dny na této stránce', exact: true }).click();
    await expect(rows).toHaveCount(0);
    await expect(page.getByRole('button', { name: /záznamy za 31\. 10\. 2026/ })).toBeVisible();
    await page.getByRole('button', { name: 'Rozbalit všechny dny na této stránce', exact: true }).click();
    await expect(rows).toHaveCount(3);
    await expect(rows.first().locator('td').first()).toHaveText('G');
    await expect(rows.first().locator('.badge')).toHaveAttribute('title', 'Český zákazník');
    await expect(rows.first().locator('.badge')).toHaveAccessibleName('G – Český zákazník');
    await expect(rows.first()).not.toContainText('16. 11. 2026');
    await expect(page.getByRole('button', { name: /záznamy za 16\. 11\. 2026/ }).locator('.daily-customer-summary'))
      .toHaveText(role === 'Worker' ? 'G – 7,5 h' : 'G – 2 h');
    await expect(page.getByRole('columnheader', { name: 'Zákazník', exact: true })).toHaveCount(0);
    await expect(rows.locator('td.description')).toHaveText(['Ranní práce', 'Pozdní práce', 'Starší práce']);
    await expect(page.locator('.daily-hours-indicator')).toHaveCount(2);
    await expect(page.locator('thead th').last()).toHaveText('Celkem');

    if (role === 'Controller') {
      await expect(page.getByLabel('Pracovník', { exact: true })).toHaveValue(workers[0].id);
      await expect(page.getByRole('columnheader', { name: 'Pracovník', exact: true })).toHaveCount(0);
      const firstRow = rows.first();
      const extraValue = firstRow.getByRole('button', { name: 'Upravit Extra, Ranní práce', exact: true });
      await extraValue.click();
      const extraInput = firstRow.getByRole('spinbutton', { name: 'Extra hodiny, Ranní práce' });
      await extraInput.fill('0.5');
      await extraInput.press('Escape');
      await expect(extraValue).toHaveText('0 h');
      await extraValue.click();
      const updatedExtra = firstRow.getByRole('spinbutton', { name: 'Extra hodiny, Ranní práce' });
      await updatedExtra.fill('1.5');
      await updatedExtra.press('Enter');
      await expect(firstRow.getByRole('button', { name: 'Upravit Extra, Ranní práce' })).toHaveText('1,5 h');
      await expect(firstRow.locator('td').nth(2)).toHaveText('Ranní práce');
      await expect(firstRow.locator('td').nth(4)).toContainText('1,5 h');
      await expect(firstRow.locator('td').last()).toHaveText('2,5 h');
      const interval = page.getByRole('button', { name: 'Upravit čas od-do, Ranní práce', exact: true });
      await interval.click();
      const start = page.getByRole('textbox', { name: 'Od, Ranní práce' });
      const end = page.getByRole('textbox', { name: 'Do, Ranní práce' });
      await expect(page.getByRole('spinbutton', { name: 'Opravený počet hodin' })).toHaveCount(0);
      await start.fill('12:00');
      await end.press('Escape');
      await expect(page.getByRole('button', { name: 'Upravit čas od-do, Ranní práce' })).toContainText('08:00–09:00');
      await page.getByRole('button', { name: 'Upravit čas od-do, Ranní práce' }).click();
      const reopenedStart = page.getByRole('textbox', { name: 'Od, Ranní práce' });
      const reopenedEnd = page.getByRole('textbox', { name: 'Do, Ranní práce' });
      await reopenedStart.fill('09:00');
      await reopenedEnd.fill('10:30');
      await reopenedEnd.press('Enter');
      await expect(page.getByRole('button', { name: 'Upravit čas od-do, Ranní práce' })).toBeVisible();
      await expect(page.locator('tbody tr:has(td.description)').first()).toContainText('3 h');
      await expect(page.locator('tbody tr:has(td.description)').first().locator('td.description')).toHaveText('Ranní práce');
      await page.getByLabel('Pracovník', { exact: true }).selectOption('');
      await expect(page.getByRole('columnheader', { name: 'Pracovník', exact: true })).toBeVisible();
      await expect(rows.first().locator('td').nth(2)).toHaveText(workers[0].displayName);
      await expect(page.getByLabel('Pracovník', { exact: true })).toHaveValue('');
      await page.getByLabel('Pracovník', { exact: true }).selectOption(workers[0].id);
      await expect(page.getByRole('columnheader', { name: 'Pracovník', exact: true })).toHaveCount(0);
    } else {
      const firstRow = rows.first();
      await expect(page.getByRole('button', { name: 'Opravit hodiny', exact: true })).toHaveCount(0);
      await expect(firstRow.locator('td').last()).toHaveText('6,5 h');
      await firstRow.getByRole('button', { name: 'Upravit řádek', exact: true }).click();
      await expect(firstRow.getByLabel(/Objednávka/)).toHaveCount(0);
      const start = page.getByRole('textbox', { name: 'Od, Ranní práce' });
      const end = page.getByRole('textbox', { name: 'Do, Ranní práce' });
      await start.fill('12:00');
      await end.press('Escape');
      await expect(firstRow.getByRole('button', { name: 'Upravit řádek', exact: true })).toBeVisible();
      await firstRow.getByRole('button', { name: 'Upravit řádek', exact: true }).click();
      const reopenedStart = page.getByRole('textbox', { name: 'Od, Ranní práce' });
      const reopenedEnd = page.getByRole('textbox', { name: 'Do, Ranní práce' });
      await reopenedStart.fill('10:00');
      await reopenedEnd.fill('11:00');
      await page.getByRole('textbox', { name: 'Popis práce, Ranní práce' }).fill('Nový popis inline');
      await reopenedEnd.press('Enter');
      await expect(page.locator('tbody tr:has(td.description)').first().locator('td.description')).toHaveText('Nový popis inline');
      await expect(page.locator('tbody tr:has(td.description)').first().locator('td').last()).toHaveText('1 h');
      const extraValue = firstRow.getByRole('button', { name: 'Upravit Extra, Nový popis inline', exact: true });
      await extraValue.click();
      const extraInput = firstRow.getByRole('spinbutton', { name: 'Extra hodiny, Nový popis inline' });
      await extraInput.fill('0.5');
      await extraInput.press('Escape');
      await expect(extraValue).toHaveText('0 h');
      await extraValue.click();
      const updatedExtra = firstRow.getByRole('spinbutton', { name: 'Extra hodiny, Nový popis inline' });
      await updatedExtra.fill('2');
      await updatedExtra.press('Enter');
      await expect(firstRow.locator('td').nth(3)).toContainText('1 h');
      await expect(firstRow.locator('td').last()).toHaveText('3 h');
    }

    const ascendingRequest = page.waitForRequest(request =>
      new URL(request.url()).searchParams.get('dateDirection') === 'asc');
    await page.getByRole('button', { name: 'Datum: od nejnovějšího. Seřadit od nejstaršího', exact: true }).click();
    expect(new URL((await ascendingRequest).url()).searchParams.has('page')).toBe(false);
    await expect(groups.first()).toContainText('31. 10. 2026');
    await expect(monthHeaders.nth(0)).toContainText('Říjen 2026');
    await expect(monthHeaders.nth(1)).toContainText('Listopad 2026');
    await expect(page.getByRole('columnheader', { name: 'Datum / alias' })).toHaveAttribute('aria-sort', 'ascending');
    await expect(rows.locator('td.description')).toHaveText(role === 'Worker'
      ? ['Starší práce', 'Nový popis inline', 'Pozdní práce']
      : ['Starší práce', 'Ranní práce', 'Pozdní práce']);
    await page.getByRole('button', { name: 'Datum: od nejstaršího. Seřadit od nejnovějšího', exact: true }).click();
    await expect(groups.first()).toContainText('16. 11. 2026');
    await page.getByRole('button', { name: 'Sbalit všechny dny na této stránce', exact: true }).click();
    await expect(rows).toHaveCount(0);
    await groups.first().click();
    await expect(rows).toHaveCount(2);
    await page.getByRole('button', { name: 'Rozbalit všechny dny na této stránce', exact: true }).click();
    await expect(rows).toHaveCount(3);
  });
}

test('keeps customer alias summaries ordered by stable customer ID', async ({ page }) => {
  const worker: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník Jedna', role: 'Worker', active: true,
  };
  const customerG: Entry['customerId'] = '00000000-0000-0000-0000-000000000002';
  const customerF: Entry['customerId'] = '00000000-0000-0000-0000-000000000001';
  const items: Entry[] = [
    { id: 'g-day1', date: '2026-11-16', customerId: customerG, customerAlias: 'G', customerName: 'G-name', customerActive: true,
      userId: worker.id, userName: worker.displayName, description: 'G práce', hours: 2,
      calculatedHours: 2, extraHours: 0, isNonBillable: false, startTime: '08:00:00', endTime: '10:00:00', version: 'g-day1' },
    { id: 'f-day1', date: '2026-11-16', customerId: customerF, customerAlias: 'F', customerName: 'F-name', customerActive: true,
      userId: worker.id, userName: worker.displayName, description: 'F práce', hours: 3,
      calculatedHours: 3, extraHours: 0, isNonBillable: false, startTime: '10:00:00', endTime: '13:00:00', version: 'f-day1' },
    { id: 'g-day2', date: '2026-11-15', customerId: customerG, customerAlias: 'G', customerName: 'G-name', customerActive: true,
      userId: worker.id, userName: worker.displayName, description: 'G práce 2', hours: 1,
      calculatedHours: 1, extraHours: 0, isNonBillable: false, startTime: '08:00:00', endTime: '09:00:00', version: 'g-day2' },
    { id: 'f-day2', date: '2026-11-15', customerId: customerF, customerAlias: 'F', customerName: 'F-name', customerActive: true,
      userId: worker.id, userName: worker.displayName, description: 'F práce 2', hours: 4,
      calculatedHours: 4, extraHours: 0, isNonBillable: false, startTime: '09:00:00', endTime: '13:00:00', version: 'f-day2' },
  ];
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') await route.fulfill({ json: worker });
    else if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
    else if (url.pathname === '/api/auth/csrf') await route.fulfill({ json: { token: 'test-token' } });
    else if (url.pathname === '/api/customers') await route.fulfill({ json: [
      { id: customerG, name: 'G-name', officialName: null, alias: 'G', active: true },
      { id: customerF, name: 'F-name', officialName: null, alias: 'F', active: true },
    ] });
    else if (url.pathname === '/api/orders') await route.fulfill({ json: [] });
    else if (url.pathname === '/api/entries/non-billable') await route.fulfill({ json: [] });
    else if (url.pathname === '/api/entries/') await route.fulfill({ json: {
      items, count: 4, page: 1, pageSize: 4, totalHours: 10, customerSummaries: [],
      dailyWorkSummaries: [
        { date: '2026-11-16', userId: worker.id, userName: worker.displayName, hours: 5 },
        { date: '2026-11-15', userId: worker.id, userName: worker.displayName, hours: 5 },
      ],
    } });
    else throw new Error(`Unexpected API request: ${url.pathname}`);
  });

  await page.goto('/');
  const day16 = page.getByRole('button', { name: /záznamy za 16\. 11\. 2026/ });
  const day15 = page.getByRole('button', { name: /záznamy za 15\. 11\. 2026/ });
  await expect(day16.locator('.daily-customer-summary')).toHaveText(['F – 3 h', 'G – 2 h']);
  await expect(day15.locator('.daily-customer-summary')).toHaveText(['F – 4 h', 'G – 1 h']);
  await expect(day16.locator('.daily-customer-summary').first()).toHaveAttribute('title', 'F-name');
  await expect(day16.locator('.date-group-meta > :first-child')).toContainText('F');
  await expect(day16.locator('.daily-work-summaries [role="img"]')).toHaveCount(1);
  await expect(day16.locator('.date-group-meta > :nth-child(3)')).toHaveClass(/date-group-count/);
});

test('switches to collapsible Monday-Sunday weeks across month boundary', async ({ page }) => {
  const worker: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník Jedna', role: 'Worker', active: true,
  };
  const items: Entry[] = [
    { id: 'dec31', date: '2026-12-31', customerId: 'customer', customerAlias: 'G', customerName: 'Český zákazník',
      customerActive: true, userId: worker.id, userName: worker.displayName, description: 'Silvestrovská práce',
      hours: 2, calculatedHours: 2, extraHours: 0, isNonBillable: false, startTime: '08:00:00', endTime: '10:00:00', version: 'dec31' },
    { id: 'jan3', date: '2027-01-03', customerId: 'customer', customerAlias: 'G', customerName: 'Český zákazník',
      customerActive: true, userId: worker.id, userName: worker.displayName, description: 'Novoroční práce',
      hours: 1, calculatedHours: 1, extraHours: 0, isNonBillable: false, startTime: '08:00:00', endTime: '09:00:00', version: 'jan3' },
  ];
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') await route.fulfill({ json: worker });
    else if (url.pathname === '/api/auth/photo') await route.fulfill({ status: 404 });
    else if (url.pathname === '/api/auth/csrf') await route.fulfill({ json: { token: 'test-token' } });
    else if (url.pathname === '/api/customers') await route.fulfill({ json: [
      { id: 'customer', name: 'Český zákazník', officialName: null, alias: 'G', active: true },
    ] });
    else if (url.pathname === '/api/orders') await route.fulfill({ json: [] });
    else if (url.pathname === '/api/entries/non-billable') await route.fulfill({ json: [] });
    else if (url.pathname === '/api/entries/') await route.fulfill({ json: {
      items, count: 2, page: 1, pageSize: 2, totalHours: 3, customerSummaries: [],
      dailyWorkSummaries: [
        { date: '2026-12-31', userId: worker.id, userName: worker.displayName, hours: 2 },
        { date: '2027-01-03', userId: worker.id, userName: worker.displayName, hours: 1 },
      ],
    } });
    else throw new Error(`Unexpected API request: ${url.pathname}`);
  });
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Podle dnů', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('button', { name: 'Podle týdnů', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Sbalit měsíc Prosinec 2026', exact: true }))
    .toHaveAttribute('aria-expanded', 'true');
  await expect(page.getByRole('button', { name: 'Sbalit týden 28. 12. 2026 – 03. 01. 2027', exact: true }))
    .toHaveAttribute('aria-expanded', 'true');
  const weekHeader = page.getByRole('button', { name: 'Sbalit týden 28. 12. 2026 – 03. 01. 2027', exact: true });
  await expect(weekHeader.locator('.week-group-summary .daily-customer-summary'))
    .toHaveText(['G – 3 h']);
  await expect(weekHeader.locator('.week-group-summary')).toContainText('Celkem v týdnu: 3 h');
  await expect(page.getByRole('button', { name: /záznamy za 31\. 12\. 2026/ })).toBeVisible();
  await expect(page.getByRole('button', { name: /záznamy za 3\. 1\. 2027/ })).toBeVisible();
  await page.getByRole('button', { name: 'Sbalit měsíc Prosinec 2026', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Rozbalit měsíc Prosinec 2026', exact: true })).toHaveAttribute('aria-expanded', 'false');
  await expect(page.getByRole('button', { name: /záznamy za 31\. 12\. 2026/ })).toHaveCount(0);
  await page.getByRole('button', { name: 'Rozbalit měsíc Prosinec 2026', exact: true }).click();
  await page.getByRole('button', { name: 'Sbalit týden 28. 12. 2026 – 03. 01. 2027', exact: true }).click();
  await expect(page.getByRole('button', { name: /záznamy za 31\. 12\. 2026/ })).toHaveCount(0);
  await page.getByRole('button', { name: 'Rozbalit týden 28. 12. 2026 – 03. 01. 2027', exact: true }).click();
  await expect(page.getByRole('button', { name: /záznamy za 31\. 12\. 2026/ })).toBeVisible();
});

test('shows all entries from one month without pagination', async ({ page }) => {
  const worker: User = {
    id: 'worker-1', username: 'worker', displayName: 'Pracovník Jedna', role: 'Worker', active: true,
  };
  const items: Entry[] = Array.from({ length: 101 }, (_, index) => ({
    id: `entry-${index}`, userId: worker.id, userName: worker.displayName,
    customerId: 'customer', customerName: 'Český zákazník', customerAlias: 'G',
    customerActive: true, date: index === 100 ? '2026-11-01' : '2026-11-16',
    startTime: '08:00:00', endTime: '09:00:00', description: `Práce ${index}`,
    hours: 1, calculatedHours: 1, extraHours: 0, isNonBillable: false, version: `version-${index}`,
  }));
  await page.route('**/api/**', async route => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/auth/me') {
      await route.fulfill({ json: worker });
    } else if (url.pathname === '/api/auth/photo' && route.request().method() === 'GET') {
      await route.fulfill({ status: 404 });
    } else if (url.pathname === '/api/auth/csrf') {
      await route.fulfill({ json: { token: 'test-token' } });
    } else if (url.pathname === '/api/customers') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/orders') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/non-billable') {
      await route.fulfill({ json: [] });
    } else if (url.pathname === '/api/entries/') {
      expect(url.searchParams.has('page')).toBe(false);
      await route.fulfill({ json: {
        items, count: items.length, page: 1, pageSize: items.length,
        totalHours: items.length, customerSummaries: [],
        dailyWorkSummaries: [
          { date: '2026-11-16', userId: worker.id, userName: worker.displayName, hours: 100 },
          { date: '2026-11-01', userId: worker.id, userName: worker.displayName, hours: 1 },
        ],
      } });
    } else {
      throw new Error(`Unexpected API request: ${url.pathname}`);
    }
  });

  await page.goto('/');
  await expect(page.locator('.month-group-row')).toHaveCount(1);
  await expect(page.locator('.month-group-row')).toContainText('Listopad 2026');
  await expect(page.locator('.month-group-row')).toContainText('Celkem v měsíci: 101 h');
  await page.getByRole('button', { name: 'Sbalit měsíc Listopad 2026', exact: true }).click();
  await expect(page.getByRole('button', { name: /záznamy za 16\. 11\. 2026/ })).toHaveCount(0);
  await expect(page.locator('.month-group-row')).toContainText('Celkem v měsíci: 101 h');
  await page.getByRole('button', { name: 'Rozbalit měsíc Listopad 2026', exact: true }).click();
  await expect(page.getByRole('button', { name: /záznamy za 16\. 11\. 2026/ })).toBeVisible();
  await expect(page.getByRole('button', { name: /záznamy za 1\. 11\. 2026/ })).toBeVisible();
  await expect(page.locator('.month-group-row')).toHaveCount(1);
  await expect(page.locator('.month-group-row')).toContainText('Listopad 2026');
  await expect(page.locator('.month-group-row')).toContainText('Celkem v měsíci: 101 h');
});
