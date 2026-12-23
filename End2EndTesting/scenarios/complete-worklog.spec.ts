import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

async function login(page: Page, username: string, password: string) {
  await page.getByLabel('Uživatelské jméno').fill(username);
  await page.getByLabel('Heslo', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
}

async function expandFirstDateGroup(page: Page) {
  const group = page.getByRole('button', { name: /^(Rozbalit|Sbalit) záznamy za / }).first();
  await expect(group).toBeVisible();
  if (await group.getAttribute('aria-expanded') === 'false') await group.click();
}

async function downloadPdf(page: Page, buttonName = 'Stáhnout PDF – Celkový výkaz', customerAlias?: string) {
  const pending = page.waitForEvent('download');
  await page.getByRole('button', { name: buttonName, exact: true }).click();
  const download = await pending;
  expect(download.suggestedFilename()).toMatch(/^vykaz-.+\.pdf$/);
  if (customerAlias) expect(download.suggestedFilename()).toContain(`-${customerAlias}.pdf`);
  const stream = await download.createReadStream();
  const chunks: Buffer[] = [];
  for await (const chunk of stream) chunks.push(Buffer.from(chunk));
  expect(Buffer.concat(chunks).subarray(0, 5).toString()).toBe('%PDF-');
}

test('complete administrator and worker lifecycle over HTTPS', async ({ page, browser, baseURL }) => {
  const username = process.env.SMOKE_ADMIN_USERNAME;
  const password = process.env.SMOKE_ADMIN_PASSWORD;
  const adminURL = process.env.PLAYWRIGHT_ADMIN_URL;
  if (!username || !password || !adminURL || !baseURL) throw new Error('Run Test-Worklog.ps1 to create an isolated test instance.');
  const suffix = Date.now().toString();
  const workerName = `Test pracovník ${suffix}`;
  const workerLogin = `worker${suffix}`;
  const controllerLogin = `controller${suffix}`;
  const alias = `G${suffix}`;
  const secondAlias = `F${suffix}`;
  const customerName = `Zkušební zákazník ${suffix}`;
  const updatedName = `${customerName} upravený`;
  const workerDescription = 'Příliš žluťoučký kůň – údržba zařízení.';
  const secondWorkerDescription = 'Kontrola a úklid pracoviště.';
  const orderNumber = `OBJ-${suffix}`;
  const orderTask = `Úkolový report ${suffix}`;
  const newPassword = `${password}-reset`;
  const finalPassword = `${password}-own`;
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));

  await test.step('Sign in and manage unique customer aliases', async () => {
    await page.goto(adminURL);
    await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
    await login(page, username, password);
    await expect(page.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
    await expect(page).toHaveTitle('Administrace výkazů práce');
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(0);
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(0);
    await page.getByRole('button', { name: 'Zákazníci', exact: true }).click();
    await page.getByLabel('Název', { exact: true }).fill(customerName);
    await page.getByLabel('Jedinečný alias').fill(alias);
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.getByText('Zákazník byl uložen.', { exact: true })).toBeVisible();
    await page.getByLabel('Název', { exact: true }).fill('Duplicitní alias');
    await page.getByLabel('Jedinečný alias').fill(alias.toLowerCase());
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.getByRole('alert')).toContainText('už existuje');
    await page.getByLabel('Název', { exact: true }).fill('Druhý zákazník');
    await page.getByLabel('Jedinečný alias').fill(secondAlias);
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Zákazník byl uložen.' })).toBeVisible();
    await page.locator('.list-row').filter({ hasText: customerName }).getByRole('button', { name: 'Upravit' }).click();
    await page.getByLabel('Název', { exact: true }).fill(updatedName);
    await page.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.locator('.list-row').filter({ hasText: updatedName })).toBeVisible();
  });

  await test.step('Create an estimated approved order', async () => {
    await page.getByRole('button', { name: 'Objednávky', exact: true }).click();
    await page.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${alias} · ${updatedName}` });
    await page.getByLabel('Číslo objednávky').fill(orderNumber);
    await page.getByLabel('Úkol', { exact: true }).fill(orderTask);
    await page.getByLabel('Odhadovaná cena (Kč)').fill('42000');
    await page.getByLabel('Objednávka schválena').check();
    await page.getByRole('button', { name: 'Uložit objednávku', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Objednávka byla uložena.' })).toBeVisible();
    await expect(page.locator('.list-row').filter({ hasText: orderNumber })).toContainText('42 000,00 Kč');
  });

  await test.step('Create worker and assign customer and controller access', async () => {
    await page.getByRole('button', { name: 'Pracovníci', exact: true }).click();
    await page.getByLabel('Jméno pracovníka').fill(workerName);
    await page.getByLabel('Uživatelské jméno').fill(workerLogin);
    await page.getByLabel('Počáteční heslo (alespoň 12 znaků)').fill(password);
    await page.getByRole('button', { name: 'Vytvořit pracovníka', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Pracovník byl vytvořen.' })).toBeVisible();
    await page.getByLabel('Pracovník', { exact: true }).selectOption({ label: workerName });
    await expect(page.getByRole('button', { name: 'Uložit přiřazení', exact: true })).toBeEnabled();
    await page.getByLabel(`${alias} · ${updatedName}`).check();
    await page.getByLabel(`${secondAlias} · Druhý zákazník`).check();
    await page.getByRole('button', { name: 'Uložit přiřazení', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Zákazníci pracovníka byli uloženi.' })).toBeVisible();
    await page.getByRole('button', { name: 'Kontroloři', exact: true }).click();
    await page.getByLabel('Jméno kontrolora').fill('Test kontrolor');
    await page.getByLabel('Uživatelské jméno').fill(controllerLogin);
    await page.getByLabel('Počáteční heslo (alespoň 12 znaků)').fill(password);
    await page.getByRole('button', { name: 'Vytvořit kontrolora', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Kontrolor byl vytvořen.' })).toBeVisible();
    await page.getByLabel('Kontrolor', { exact: true }).selectOption({ label: 'Test kontrolor' });
    await expect(page.getByRole('button', { name: 'Uložit přiřazení', exact: true })).toBeEnabled();
    await page.getByLabel(workerName).check();
    await page.getByRole('button', { name: 'Uložit přiřazení', exact: true }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Pracovníci kontrolora byli přiřazeni.' })).toBeVisible();
    await expect(page.locator('.list-row').filter({ hasText: 'Test kontrolor' }))
      .toContainText(`Přiřazení pracovníci: ${workerName}`);
    await page.getByRole('button', { name: 'Pracovníci', exact: true }).click();
    await page.getByRole('button', { name: 'Kontroloři', exact: true }).click();
    await expect(page.locator('.list-row').filter({ hasText: 'Test kontrolor' }))
      .toContainText(`Přiřazení pracovníci: ${workerName}`);
  });

  await test.step('Worker isolation, entry editing, filters and PDF download', async () => {
    await page.getByRole('button', { name: 'Odhlásit se', exact: true }).click();
    const alternateWorkerURL = new URL(baseURL);
    alternateWorkerURL.hostname = '127.0.0.1';
    await page.goto(alternateWorkerURL.href);
    await expect(page).toHaveURL(new URL('/', baseURL).href);
    await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
    await expect(page).toHaveTitle('Výkazy práce');
    await login(page, workerLogin, password);
    await expect(page.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Pracovníci', exact: true })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Zákazníci', exact: true })).toHaveCount(0);
    await page.getByRole('button', { name: '+ Přidat práci', exact: true }).click();
    const form = page.locator('.entry-form').filter({ has: page.getByRole('heading', { name: 'Nový záznam práce' }) });
    await form.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${alias} · ${updatedName}` });
    await expect(form.getByLabel(/Objednávka/)).toHaveCount(0);
    await form.getByLabel('Od', { exact: true }).fill('08:00');
    await form.getByLabel('Do', { exact: true }).fill('15:30');
    await expect(form.getByLabel('Odpracované hodiny')).toContainText('7,5 h');
    await expect(form.getByLabel('Extra hodiny')).toHaveValue('0');
    await form.getByLabel('Extra hodiny').fill('0.5');
    await expect(form.getByLabel('Celkem')).toContainText('8 h');
    await form.getByLabel('Popis vykonané práce').fill(workerDescription);
    await form.getByRole('button', { name: 'Uložit záznam' }).click();
    const collapsedGroup = page.getByRole('button', { name: /^Rozbalit záznamy za / }).first();
    await expect(collapsedGroup).toHaveAttribute('aria-expanded', 'false');
    await expect(collapsedGroup).toContainText('1 záznam');
    await expect(collapsedGroup).toContainText('8 / 24 h');
    await expect(collapsedGroup.locator('.daily-hours-indicator')).toHaveAttribute('data-state', 'green');
    const dialArc = await collapsedGroup.locator('.daily-hours-dial-progress').getAttribute('stroke-dasharray');
    expect(Number(dialArc?.split(' ')[0])).toBeCloseTo(8 / 24 * 100, 1);
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toHaveCount(0);

    await page.getByRole('button', { name: '+ Přidat práci', exact: true }).click();
    const secondForm = page.locator('.entry-form').filter({ has: page.getByRole('heading', { name: 'Nový záznam práce' }) });
    await secondForm.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${secondAlias} · Druhý zákazník` });
    await expect(secondForm.getByLabel(/Objednávka/)).toHaveCount(0);
    await secondForm.getByLabel('Od', { exact: true }).fill('16:30');
    await secondForm.getByLabel('Do', { exact: true }).fill('17:00');
    const descriptionField = secondForm.getByLabel('Popis vykonané práce');
    await descriptionField.fill('Příliš žluťoučký');
    const suggestion = secondForm.getByRole('option', { name: workerDescription, exact: true });
    await expect(suggestion).toBeVisible();
    await suggestion.click();
    await expect(descriptionField).toHaveValue(workerDescription);
    await descriptionField.press('ArrowDown');
    await expect(suggestion).toBeVisible();
    await descriptionField.press('Escape');
    await descriptionField.fill(secondWorkerDescription);
    await secondForm.getByRole('button', { name: 'Uložit záznam' }).click();
    const groupedDay = page.getByRole('button', { name: /^Rozbalit záznamy za / }).first();
    await expect(groupedDay).toHaveAttribute('aria-expanded', 'false');
    await expect(groupedDay).toContainText('2 záznamy');
    await expect(groupedDay).toContainText('8,5 / 24 h');
    await expect(groupedDay.locator('.daily-hours-indicator')).toHaveCount(1);
    await expect(groupedDay).toContainText(/pondělí|úterý|středa|čtvrtek|pátek|sobota|neděle/);
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toHaveCount(0);
    await expect(page.getByRole('cell', { name: secondWorkerDescription, exact: true })).toHaveCount(0);
    await groupedDay.click();
    await expect(page.getByRole('button', { name: /^Sbalit záznamy za / }).first()).toHaveAttribute('aria-expanded', 'true');
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
    await expect(page.getByRole('cell', { name: secondWorkerDescription, exact: true })).toBeVisible();
    const displayedTimes = await page.locator('.table-scroll tbody tr:has(td.description)')
      .evaluateAll(rows => rows.map(row => row.querySelectorAll('td')[1].textContent?.trim()));
    expect(displayedTimes).toEqual(['08:00–15:30', '16:30–17:00']);
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(2);
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(2);
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary').filter({ hasText: alias })).toContainText('8 h');
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary').filter({ hasText: secondAlias })).toContainText('0,5 h');
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary').filter({ hasText: alias })).toContainText('1 záznam');
    const companyReports = page.getByRole('button', { name: /^Stáhnout PDF – (?!Celkový výkaz)/ });
    await expect(companyReports).toHaveCount(2);
    await expect(companyReports.first()).toHaveAttribute('aria-label', new RegExp(secondAlias));
    await downloadPdf(page, `Stáhnout PDF – ${alias} – ${updatedName}`, alias);
    const rtfPending = page.waitForEvent('download');
    await page.getByRole('button', { name: `Stáhnout RTF – ${alias} – ${updatedName}`, exact: true }).click();
    const rtfDownload = await rtfPending;
    expect(rtfDownload.suggestedFilename()).toContain(`-${alias}.rtf`);
    const rtfStream = await rtfDownload.createReadStream();
    const rtfChunks: Buffer[] = [];
    for await (const chunk of rtfStream) rtfChunks.push(Buffer.from(chunk));
    expect(Buffer.concat(rtfChunks).subarray(0, 5).toString()).toBe('{\\rtf');
    await downloadPdf(page);
    await downloadPdf(page, 'Stáhnout úkolový výkaz PDF');
    const taskProjectReports = page.getByRole('button', { name: /^Stáhnout úkolový výkaz PDF – / });
    await expect(taskProjectReports).toHaveCount(2);
    await downloadPdf(page, `Stáhnout úkolový výkaz PDF – ${alias} – ${updatedName}`, alias);
    await expect(page.getByRole('heading', { name: 'Denní souhrnný výkaz bez časů Od–Do' })).toHaveCount(0);
    const selectedReportMonth = await page.getByLabel('Měsíc výkazu').inputValue();
    await page.getByLabel('Měsíc výkazu').fill('2024-01');
    await expect(companyReports).toHaveCount(0);
    await page.getByLabel('Měsíc výkazu').fill(selectedReportMonth);
    await expect(companyReports).toHaveCount(2);
    const controllerContext = await browser.newContext({ baseURL, ignoreHTTPSErrors: true });
    try {
      const controllerPage = await controllerContext.newPage();
      await controllerPage.goto('/');
      await login(controllerPage, controllerLogin, password);
      await expect(controllerPage.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
      await expect(controllerPage.getByRole('button', { name: 'Zákazníci', exact: true })).toHaveCount(0);
      await expect(controllerPage.getByLabel('Pracovník', { exact: true }).locator('option:checked')).toHaveText(workerName);
      await expect(controllerPage.getByRole('button', { name: 'Stáhnout PDF – Celkový výkaz', exact: true })).toBeEnabled();
      await expect(controllerPage.getByRole('button', { name: /^Rozbalit záznamy za / }).first())
        .toContainText('8,5 / 24 h');
      await controllerPage.getByRole('button', { name: /^Rozbalit záznamy za / }).first().click();
      await expect(controllerPage.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
      const controllerRow = controllerPage.getByRole('row').filter({ hasText: workerDescription });
      await expect(controllerRow
        .getByRole('button', { name: `Upravit čas od-do, ${workerDescription}`, exact: true })).toBeVisible();
      await expect(controllerRow
        .getByRole('button', { name: `Upravit Extra, ${workerDescription}`, exact: true })).toBeVisible();
      await expect(controllerRow
        .getByRole('button', { name: 'Smazat', exact: true })).toHaveCount(0);
      await downloadPdf(controllerPage, `Stáhnout PDF – ${alias} – ${updatedName}`, alias);
    } finally { await controllerContext.close(); }
    await page.getByRole('button', { name: /^Sbalit záznamy za / }).first().click();
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toHaveCount(0);
    await expandFirstDateGroup(page);

    const workerRow = page.getByRole('row').filter({ hasText: workerDescription });
    await workerRow.getByRole('button', { name: 'Upravit řádek', exact: true }).click();
    await workerRow.getByRole('textbox', { name: `Do, ${workerDescription}`, exact: true }).fill('16:15');
    await workerRow.getByRole('button', { name: 'Uložit', exact: true }).click();
    await expect(page.getByRole('cell', { name: /^8,75 / })).toBeVisible();
    await expect(page.locator('.date-group-toggle').first()).toContainText('9,25 / 24 h');
    await page.getByRole('row').filter({ hasText: workerDescription })
      .getByRole('button', { name: `Upravit Extra, ${workerDescription}`, exact: true }).click();
    const extraInput = page.getByRole('spinbutton', { name: `Extra hodiny, ${workerDescription}`, exact: true });
    await extraInput.fill('0.75');
    await extraInput.press('Enter');
    await expect(page.getByRole('cell', { name: /^9 / })).toBeVisible();
    await expect(page.locator('.date-group-toggle').first()).toContainText('9,5 / 24 h');
    await expect(page.getByRole('cell', { name: '08:00–16:15' })).toBeVisible();
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary').filter({ hasText: alias })).toContainText('9 h');
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary').filter({ hasText: secondAlias })).toContainText('0,5 h');
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(2);
    const breakdownTotals = await page.locator('.stat').evaluateAll(cards => {
      const number = (value: string | null) => Number(value?.match(/[\d,]+/)?.[0].replace(',', '.') ?? 0);
      return {
        hours: number(cards[0].querySelector(':scope > strong')?.textContent ?? null),
        breakdownHours: [...cards[0].querySelectorAll('.customer-summary > strong')]
          .reduce((sum, item) => sum + number(item.textContent), 0),
        entries: number(cards[1].querySelector(':scope > strong')?.textContent ?? null),
        breakdownEntries: [...cards[1].querySelectorAll('.customer-summary > strong')]
          .reduce((sum, item) => sum + number(item.textContent), 0),
      };
    });
    expect(breakdownTotals.breakdownHours).toBe(breakdownTotals.hours);
    expect(breakdownTotals.breakdownEntries).toBe(breakdownTotals.entries);
    await page.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${secondAlias} · Druhý zákazník` });
    await expect(page.getByRole('cell', { name: secondWorkerDescription, exact: true })).toBeVisible();
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(1);
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(1);
    await page.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${alias} · ${updatedName}` });
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(1);
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary').first()).toContainText('1 záznam');
    const from = await page.getByLabel('Od', { exact: true }).inputValue();
    const to = await page.getByLabel('Do', { exact: true }).inputValue();
    await page.getByLabel('Zákazník', { exact: true }).selectOption('');
    await page.getByLabel('Od', { exact: true }).fill('2024-01-01');
    await page.getByLabel('Do', { exact: true }).fill('2024-01-31');
    await expect(page.getByRole('heading', { name: 'Zatím žádná práce v přehledu' })).toBeVisible();
    await expect(page.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(0);
    await expect(page.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(0);
    await page.getByLabel('Od', { exact: true }).fill(from);
    await page.getByLabel('Do', { exact: true }).fill(to);
    await page.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${alias} · ${updatedName}` });
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
    await page.getByLabel('Od', { exact: true }).fill('2024-02-02');
    await page.getByLabel('Do', { exact: true }).fill('2024-02-01');
    await expect(page.getByRole('alert')).toContainText('Vyberte období');
    await page.getByLabel('Od', { exact: true }).fill(from);
    await page.getByLabel('Do', { exact: true }).fill(to);
    await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
    await downloadPdf(page);
  });

  await test.step('Worker session cannot open the separate administration application', async () => {
    const deniedContext = await browser.newContext({ baseURL: adminURL, ignoreHTTPSErrors: true });
    try {
      const cookies = await page.context().cookies(baseURL);
      await deniedContext.addCookies(cookies.map(cookie => ({ ...cookie, domain: new URL(adminURL).hostname })));
      const denied = await deniedContext.newPage();
      await denied.goto('/');
      await expect(denied.getByRole('heading', { name: 'Přístup pouze pro superadministrátory' })).toBeVisible();
      await expect(denied.getByRole('button', { name: 'Pracovníci', exact: true })).toHaveCount(0);
      await expect(denied.getByRole('button', { name: 'Zákazníci', exact: true })).toHaveCount(0);
    } finally { await deniedContext.close(); }
  });

  const adminContext = await browser.newContext({ baseURL: adminURL, ignoreHTTPSErrors: true });
  const admin = await adminContext.newPage();
  admin.on('pageerror', error => errors.push(error.message));
  try {
    await test.step('Admin worker/customer filtering and worker PDF export', async () => {
      await admin.goto('/');
      await login(admin, username, password);
      await admin.getByLabel('Pracovník', { exact: true }).selectOption({ label: workerName });
      await admin.getByLabel('Zákazník', { exact: true }).selectOption({ label: `${alias} · ${updatedName}` });
      await expandFirstDateGroup(admin);
      await expect(admin.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
      await expect(admin.locator('[aria-label="Hodiny podle zákazníka"] .customer-summary')).toHaveCount(1);
      await expect(admin.locator('[aria-label="Počet záznamů podle zákazníka"] .customer-summary')).toHaveCount(1);
      await expect(admin.getByRole('button', { name: `Stáhnout PDF – ${alias} – ${updatedName}` })).toBeVisible();
      await expect(admin.getByRole('button', { name: 'Upravit', exact: true })).toHaveCount(0);
      await downloadPdf(admin);
    });

    await test.step('Customer deactivation preserves history and allows only existing associations', async () => {
      await admin.getByRole('button', { name: 'Zákazníci', exact: true }).click();
      const customerRow = admin.locator('.list-row').filter({ hasText: updatedName });
      await customerRow.getByRole('button', { name: 'Upravit' }).click();
      await admin.getByLabel('Aktivní zákazník').uncheck();
      await admin.getByRole('button', { name: 'Uložit', exact: true }).click();
      await expect(customerRow).toContainText('Neaktivní');
      await page.reload();
      await expandFirstDateGroup(page);
      await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
      const historicalRow = page.getByRole('row').filter({ hasText: workerDescription });
      await historicalRow.getByRole('button', { name: 'Upravit řádek', exact: true }).click();
      await expect(historicalRow.getByLabel(/Objednávka/)).toHaveCount(0);
      await expect(historicalRow.getByLabel(`Zákazník, ${workerDescription}`, { exact: true })
        .locator('option:checked')).toContainText('neaktivní');
      await expect(historicalRow).toContainText('8,25 h');
      await expect(historicalRow).toContainText('0,75 h');
      await historicalRow.getByRole('button', { name: 'Uložit', exact: true }).click();
      await expect(page.getByRole('cell', { name: /^9 / })).toBeVisible();
      await page.getByRole('button', { name: '+ Přidat práci', exact: true }).click();
      const form = page.locator('.entry-form').filter({ has: page.getByRole('heading', { name: 'Nový záznam práce' }) });
      await expect(form.getByLabel('Zákazník', { exact: true }).getByRole('option', { name: new RegExp(alias) })).toHaveCount(0);
      await form.getByRole('button', { name: 'Zavřít', exact: true }).click();
      await customerRow.getByRole('button', { name: 'Upravit' }).click();
      await admin.getByLabel('Aktivní zákazník').check();
      await admin.getByRole('button', { name: 'Uložit', exact: true }).click();
      await expect(customerRow).toContainText('Aktivní');
    });

    await test.step('Admin password reset invalidates existing worker sessions', async () => {
      await admin.getByRole('button', { name: 'Pracovníci', exact: true }).click();
      await admin.locator('.list-row').filter({ hasText: workerName }).getByRole('button', { name: 'Nové heslo' }).click();
      const form = admin.locator('form').filter({ has: admin.getByRole('heading', { name: `Nové heslo: ${workerName}` }) });
      await form.getByLabel('Nové heslo', { exact: true }).fill(newPassword);
      await form.getByRole('button', { name: 'Změnit heslo', exact: true }).click();
      await expect(admin.getByRole('status').filter({ hasText: 'Heslo bylo změněno' })).toBeVisible();
      await page.reload();
      await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
      await login(page, workerLogin, password);
      await expect(page.getByRole('alert')).toContainText('Neplatné přihlašovací údaje');
      await login(page, workerLogin, newPassword);
      await expect(page.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
    });

    await test.step('Worker changes own password and signs in again', async () => {
      await page.getByRole('button', { name: 'Můj účet', exact: true }).click();
      await page.getByLabel('Současné heslo').fill(newPassword);
      await page.getByLabel('Nové heslo (12–256 znaků)').fill(finalPassword);
      await page.getByLabel('Zopakovat nové heslo').fill('not-the-same-password');
      await page.getByRole('button', { name: 'Změnit heslo a odhlásit se' }).click();
      await expect(page.getByRole('alert')).toContainText('Nová hesla se neshodují');
      await page.getByLabel('Zopakovat nové heslo').fill(finalPassword);
      await page.getByRole('button', { name: 'Změnit heslo a odhlásit se' }).click();
      await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
      await login(page, workerLogin, finalPassword);
      await expect(page.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
    });

    await test.step('Account deactivation, denied sign-in and reactivation', async () => {
      const row = admin.locator('.list-row').filter({ hasText: workerName });
      admin.once('dialog', dialog => dialog.accept());
      await row.getByRole('button', { name: 'Deaktivovat', exact: true }).click();
      await expect(row).toContainText('Neaktivní');
      await page.reload();
      await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
      await login(page, workerLogin, finalPassword);
      await expect(page.getByRole('alert')).toContainText('Neplatné přihlašovací údaje');
      admin.once('dialog', dialog => dialog.accept());
      await row.getByRole('button', { name: 'Aktivovat', exact: true }).click();
      await expect(row.getByRole('button', { name: 'Deaktivovat', exact: true })).toBeVisible();
      await login(page, workerLogin, finalPassword);
      await expect(page.getByRole('heading', { name: 'Přehled práce' })).toBeVisible();
    });

    await test.step('Delete confirmation, empty state and mobile layout', async () => {
      await expandFirstDateGroup(page);
      page.once('dialog', dialog => dialog.dismiss());
      await page.getByRole('row').filter({ hasText: workerDescription }).getByRole('button', { name: 'Smazat', exact: true }).click();
      await expect(page.getByRole('cell', { name: workerDescription, exact: true })).toBeVisible();
      page.once('dialog', dialog => dialog.accept());
      await page.getByRole('row').filter({ hasText: workerDescription }).getByRole('button', { name: 'Smazat', exact: true }).click();
      await expect(page.getByRole('cell', { name: secondWorkerDescription, exact: true })).toBeVisible();
      page.once('dialog', dialog => dialog.accept());
      await page.getByRole('row').filter({ hasText: secondWorkerDescription }).getByRole('button', { name: 'Smazat', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Zatím žádná práce v přehledu' })).toBeVisible();
      await downloadPdf(page);
      await page.setViewportSize({ width: 390, height: 844 });
      await expect(page.getByRole('button', { name: 'Odhlásit se', exact: true })).toBeVisible();
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
    });

    await test.step('Network errors are visible and retry recovers the page', async () => {
      await page.route('**/api/entries/?*', route => route.abort('failed'));
      await page.reload();
      const entriesSection = page.locator('section.card').filter({ has: page.getByRole('heading', { name: 'Výkazy' }) });
      await expect(entriesSection.getByRole('alert')).toBeVisible();
      await page.unroute('**/api/entries/?*');
      await page.getByRole('button', { name: 'Zkusit znovu', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Zatím žádná práce v přehledu' })).toBeVisible();
      await page.getByRole('button', { name: 'Odhlásit se', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Vítejte zpět' })).toBeVisible();
    });
    expect(errors).toEqual([]);
  } finally { await adminContext.close(); }
});
