import { cloneElement, Fragment, useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import type { FormEvent, KeyboardEvent as ReactKeyboardEvent, ReactElement } from 'react';
import { api, deleteProfilePhoto, downloadDataBundle, downloadReport, downloadTaskReport, HttpError, restoreDataBundle, uploadProfilePhoto, validateDataBundle } from './api';
import type { Customer, CustomerSummary, DailyWorkSummary, DataRecoveryCounts, Entry, EntryPage, User, WorkOrder } from './api';
import { calculatedHours, dailyHoursProgress, dailyHoursState, decemberToToday, formatDate, formatMonth, formatWeekday, formatWeekRange, groupByDate, groupByMonth, groupByWeek, groupWeeksByMonth, hours, monthRange, today } from './dates';
import { mergeDescriptionSuggestions } from './descriptionSuggestions';

type Notify = (message: string, error?: boolean) => void;
type Tab = 'entries' | 'customers' | 'orders' | 'users' | 'controllers' | 'data' | 'account';

function message(error: unknown): string {
  return error instanceof Error ? error.message : 'Nastala neočekávaná chyba.';
}

function Field({ label, children }: { label: string; children: ReactElement<{ id?: string }> }) {
  const id = useId();
  return <div className="field"><label htmlFor={id}>{label}</label>{cloneElement(children, { id })}</div>;
}

export function App({ administration = false }: { administration?: boolean }) {
  const [user, setUser] = useState<User | null>(null);
  const [loading, setLoading] = useState(true);
  const [initialError, setInitialError] = useState('');
  const [notice, setNotice] = useState<{ text: string; error: boolean } | null>(null);
  const [tab, setTab] = useState<Tab>('entries');
  const [profilePhotoUrl, setProfilePhotoUrl] = useState<string | null>(null);
  const [profilePhotoError, setProfilePhotoError] = useState('');
  const [profilePhotoRevision, setProfilePhotoRevision] = useState(0);
  const notify: Notify = useCallback((text, error = false) => setNotice({ text, error }), []);

  const loadSession = useCallback(async () => {
    setLoading(true);
    setInitialError('');
    try { setUser(await api<User>('/api/auth/me')); }
    catch (error) {
      if (!(error instanceof HttpError && error.status === 401)) setInitialError(message(error));
    } finally { setLoading(false); }
  }, []);

  useEffect(() => {
    let active = true;
    let objectUrl: string | null = null;
    setProfilePhotoUrl(null);
    setProfilePhotoError('');
    if (!user) return;

    fetch('/api/auth/photo', { credentials: 'same-origin' })
      .then(async response => {
        if (response.status === 404) return null;
        if (!response.ok) throw new Error('Profilovou fotografii se nepodařilo načíst.');
        return response.blob();
      })
      .then(blob => {
        if (!active) return;
        objectUrl = blob ? URL.createObjectURL(blob) : null;
        setProfilePhotoUrl(objectUrl);
      })
      .catch(error => { if (active) setProfilePhotoError(message(error)); });

    return () => {
      active = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [user?.id, profilePhotoRevision]);

  useEffect(() => {
    void loadSession();
    const expired = () => {
      setUser(null);
      setTab('entries');
      notify('Přihlášení vypršelo nebo byl účet změněn. Přihlaste se znovu.', true);
    };
    window.addEventListener('auth-expired', expired);
    return () => window.removeEventListener('auth-expired', expired);
  }, [loadSession, notify]);

  async function logout() {
    try { await api('/api/auth/logout', 'POST'); setUser(null); setTab('entries'); setNotice(null); }
    catch (error) { notify(message(error), true); }
  }

  if (loading) return <div className="loading" role="status">Načítání výkazů…</div>;
  if (initialError) return <div className="login-shell"><div className="card">
    <h1>Aplikace není dostupná</h1><p role="alert">{initialError}</p>
    <button className="btn" onClick={() => void loadSession()}>Zkusit znovu</button>
  </div></div>;
  if (!user) return <Login onLogin={value => { setUser(value); setNotice(null); }} notice={notice} />;
  if (administration ? user.role !== 'SuperAdmin' : user.role === 'SuperAdmin') return <div className="login-shell"><div className="card">
    <h1>{administration ? 'Přístup pouze pro superadministrátory' : 'Použijte administraci'}</h1>
    <p role="alert">{administration ? 'K administrační aplikaci nemáte oprávnění.' : 'Superadministrátor se přihlašuje do administrační aplikace.'}</p>
    {notice?.error && <p role="alert" className="notice error">{notice.text}</p>}
    <button className="btn" onClick={() => void logout()}>Odhlásit se</button>
  </div></div>;

  const titles: Record<Tab, string> = {
    entries: 'Přehled práce', customers: 'Zákazníci', orders: 'Objednávky', users: 'Pracovníci',
    controllers: 'Kontroloři', data: 'Záloha a obnova', account: 'Můj účet',
  };
  return <div className="app-shell">
    <aside className="sidebar">
      <div className="brand"><span className={`brand-icon${profilePhotoUrl ? ' brand-photo' : ''}`}>
        {profilePhotoUrl
          ? <img src={profilePhotoUrl} alt={`Profilová fotografie uživatele ${user.displayName}`} />
          : 'V'}
      </span><div>{administration ? 'Administrace výkazů' : 'Výkazy práce'}<small>{administration ? 'Zákazníci, pracovníci a přehledy.' : 'Každá hodina má své místo.'}</small></div></div>
      <nav aria-label="Hlavní navigace">
        <button className={tab === 'entries' ? 'selected' : ''} onClick={() => setTab('entries')}>Výkazy práce</button>
        {administration && <>
          <button className={tab === 'customers' ? 'selected' : ''} onClick={() => setTab('customers')}>Zákazníci</button>
          <button className={tab === 'orders' ? 'selected' : ''} onClick={() => setTab('orders')}>Objednávky</button>
          <button className={tab === 'users' ? 'selected' : ''} onClick={() => setTab('users')}>Pracovníci</button>
          <button className={tab === 'controllers' ? 'selected' : ''} onClick={() => setTab('controllers')}>Kontroloři</button>
          <button className={tab === 'data' ? 'selected' : ''} onClick={() => setTab('data')}>Záloha a obnova</button>
        </>}
        <button className={tab === 'account' ? 'selected' : ''} onClick={() => setTab('account')}>Můj účet</button>
      </nav>
      <div className="profile"><strong>{user.displayName}</strong>
        <span>{user.role === 'SuperAdmin' ? 'Superadministrátor' : user.role === 'Controller' ? 'Kontrolor' : 'Pracovník'}</span>
        <button onClick={() => void logout()}>Odhlásit se</button>
      </div>
    </aside>
    <main>
      <header className="page-header"><div><p className="eyebrow">VÝKAZY PRÁCE</p><h1>{titles[tab]}</h1></div>
        <span className="today">{formatDate(today())}</span></header>
      {notice && <div role={notice.error ? 'alert' : 'status'} className={`notice ${notice.error ? 'error' : ''}`}>
        <span>{notice.text}</span><button aria-label="Zavřít oznámení" onClick={() => setNotice(null)}>×</button>
      </div>}
      {tab === 'entries' && <Entries user={user} notify={notify} administration={administration} />}
      {tab === 'customers' && administration && <Customers notify={notify} />}
      {tab === 'orders' && administration && <Orders notify={notify} />}
      {tab === 'users' && administration && <Users notify={notify} />}
      {tab === 'controllers' && administration && <Controllers notify={notify} />}
      {tab === 'data' && administration && <DataRecovery notify={notify} />}
      {tab === 'account' && <Account user={user} notify={notify} photoUrl={profilePhotoUrl} photoError={profilePhotoError}
        onPhotoChanged={() => setProfilePhotoRevision(value => value + 1)}
        onChanged={() => { setUser(null); setTab('entries'); }} />}
    </main>
  </div>;
}

function DataRecovery({ notify }: { notify: Notify }) {
  const [file, setFile] = useState<File | null>(null);
  const [counts, setCounts] = useState<DataRecoveryCounts | null>(null);
  const [busy, setBusy] = useState(false);

  async function download() {
    setBusy(true);
    try { await downloadDataBundle(); notify('Záloha CSV stažena.'); }
    catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }

  async function preview() {
    if (!file) return;
    setBusy(true);
    setCounts(null);
    try {
      setCounts(await validateDataBundle(file));
      notify('Záloha je platná. Před obnovou zkontrolujte počty záznamů níže.');
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }

  async function restore() {
    if (!file || !counts) return;
    const confirmation = window.prompt(
      'Tato akce nahradí všechna aplikační data. Pro pokračování napište přesně: NAHRADIT VŠECHNA DATA'
    );
    if (confirmation !== 'NAHRADIT VŠECHNA DATA') {
      if (confirmation !== null) notify('Obnova zrušena: potvrzovací text se neshoduje.', true);
      return;
    }

    setBusy(true);
    try {
      await restoreDataBundle(file, confirmation);
      setFile(null);
      setCounts(null);
      notify('Data byla obnovena. Hesla pracovníků a kontrolorů je nutné znovu nastavit.');
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }

  return <section className="card recovery-card">
    <h2>CSV záloha a obnova dat</h2>
    <p className="muted">Záloha stáhne ZIP s UTF-8 CSV soubory a manifestem. Obsahuje zákazníky, objednávky, profily a role uživatelů, přiřazení a výkazy včetně stabilních ID. Neobsahuje hesla, jejich hashe, tokeny ani tajné údaje.</p>
    <button className="btn" type="button" disabled={busy} onClick={() => void download()}>
      {busy ? 'Zpracování…' : 'Stáhnout CSV zálohu'}
    </button>
    <div className="recovery-warning" role="note">
      Obnova trvale nahradí všechna aplikační data. Před ní server vytvoří a ověří vlastní zálohu. Účet SuperAdmin nastavený v .env zůstane zachován; importované účty pracovníků a kontrolorů dostanou nové náhodné přihlašovací údaje, které musí administrátor nastavit.
    </div>
    <Field label="Soubor zálohy (.zip)">
      <input type="file" accept=".zip,application/zip" disabled={busy}
        onChange={event => { setFile(event.target.files?.[0] ?? null); setCounts(null); }} />
    </Field>
    <div className="recovery-actions">
      <button className="btn-secondary" type="button" disabled={!file || busy} onClick={() => void preview()}>
        Ověřit zálohu
      </button>
      <button className="btn-danger" type="button" disabled={!file || !counts || busy} onClick={() => void restore()}>
        Nahradit aplikační data
      </button>
    </div>
    {counts && <div className="recovery-counts" role="status" aria-live="polite">
      <strong>Ověřený obsah</strong>
      <span>Zákazníci: {counts.customers}</span>
      <span>Uživatelské profily: {counts.users}</span>
      <span>Přiřazení pracovník–zákazník: {counts.workerCustomerAssignments}</span>
      <span>Přiřazení kontrolor–pracovník: {counts.controllerWorkerAssignments}</span>
      <span>Objednávky: {counts.orders ?? 0}</span>
      <span>Výkazy: {counts.entries}</span>
    </div>}
  </section>;
}

function Login({ onLogin, notice }: { onLogin: (user: User) => void; notice: { text: string; error: boolean } | null }) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit(event: FormEvent) {
    event.preventDefault(); setError(''); setBusy(true);
    try { onLogin(await api<User>('/api/auth/login', 'POST', { username, password })); }
    catch (error) { setError(message(error)); }
    finally { setBusy(false); }
  }
  return <div className="login-shell"><div className="login-intro">
    <span className="brand-icon">V</span><p className="eyebrow">JEDNODUŠE. PŘEHLEDNĚ.</p>
    <h1>Vaše práce.<br />Na jednom místě.</h1><p>Zaznamenejte odpracované hodiny, vyberte zákazníka a mějte přehled o každém měsíci.</p>
  </div><form className="card login-card" onSubmit={submit}>
    <h2>Vítejte zpět</h2><p className="muted">Přihlaste se ke svým výkazům práce.</p>
    {(error || notice) && <p className={`notice ${error || notice?.error ? 'error' : ''}`} role={error || notice?.error ? 'alert' : 'status'}>{error || notice?.text}</p>}
    <Field label="Uživatelské jméno"><input autoComplete="username" required maxLength={100} value={username} onChange={e => setUsername(e.target.value)} /></Field>
    <Field label="Heslo"><input type="password" autoComplete="current-password" required maxLength={256} value={password} onChange={e => setPassword(e.target.value)} /></Field>
    <button className="btn" disabled={busy}>{busy ? 'Přihlašování…' : 'Přihlásit se'}</button>
    <p className="muted text-sm">Přístup vám vytvoří administrátor.</p>
  </form></div>;
}

function Entries({ user, notify, administration }: { user: User; notify: Notify; administration: boolean }) {
  const controller = user.role === 'Controller';
  const worker = user.role === 'Worker';
  const initialMonth = today().slice(0, 7);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [range, setRange] = useState(monthRange(initialMonth));
  const [customerId, setCustomerId] = useState('');
  const [userId, setUserId] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<EntryPage | null>(null);
  const [nonBillableEntries, setNonBillableEntries] = useState<Entry[] | null>(null);
  const [nonBillableError, setNonBillableError] = useState('');
  const [busy, setBusy] = useState(false);
  const [loadError, setLoadError] = useState('');
  const [editing, setEditing] = useState<Entry | null>(null);
  const [showForm, setShowForm] = useState(false);
  const [revision, setRevision] = useState(0);
  const [reportMonth, setReportMonth] = useState(initialMonth);
  const [reportBusy, setReportBusy] = useState(false);
  const [taskRange, setTaskRange] = useState(decemberToToday);
  const [taskReportBusy, setTaskReportBusy] = useState(false);
  const [rangeCustomers, setRangeCustomers] = useState<CustomerSummary[]>([]);
  const [rangeSummaryBusy, setRangeSummaryBusy] = useState(false);
  const [rangeSummaryError, setRangeSummaryError] = useState('');
  const [monthlyCustomers, setMonthlyCustomers] = useState<CustomerSummary[]>([]);
  const [monthlySummaryBusy, setMonthlySummaryBusy] = useState(false);
  const [monthlySummaryError, setMonthlySummaryError] = useState('');
  const [deleting, setDeleting] = useState('');
  const [expandedDates, setExpandedDates] = useState<Set<string>>(() => new Set());
  const [collapsedMonths, setCollapsedMonths] = useState<Set<string>>(() => new Set());
  const [collapsedWeeks, setCollapsedWeeks] = useState<Set<string>>(() => new Set());
  const [viewMode, setViewMode] = useState<'month' | 'week'>('month');
  const [dateDirection, setDateDirection] = useState<'asc' | 'desc'>('desc');
  const workerSelectionInitialized = useRef(false);
  const showWorkerColumn = (administration || controller) && !userId;
  const dateGroups = groupByDate(data?.items ?? [], dateDirection);
  const monthGroups = groupByMonth(dateGroups);
  const weekGroups = groupByWeek(dateGroups);
  const monthWeekGroups = groupWeeksByMonth(weekGroups);
  const knownDescriptions = useMemo(
    () => (data?.items ?? []).map(entry => entry.description),
    [data?.items],
  );
  const allDatesExpanded = viewMode === 'month'
    ? monthGroups.length > 0 && monthGroups.every(month =>
      !collapsedMonths.has(month.month) && month.days.every(group => expandedDates.has(group.date)))
    : monthWeekGroups.length > 0 && monthWeekGroups.every(month =>
      !collapsedMonths.has(month.month) && month.weeks.every(week =>
        !collapsedWeeks.has(week.week) && week.days.every(group => expandedDates.has(group.date))));
  const sortLabel = dateDirection === 'desc'
    ? 'Datum: od nejnovějšího. Seřadit od nejstaršího'
    : 'Datum: od nejstaršího. Seřadit od nejnovějšího';
  const expandLabel = `${allDatesExpanded ? 'Sbalit' : 'Rozbalit'} všechny dny na této stránce`;
  const toggleAllDates = () => {
    if (allDatesExpanded) {
      setExpandedDates(new Set());
      return;
    }
    setCollapsedMonths(new Set());
    if (viewMode === 'week') setCollapsedWeeks(new Set());
    setExpandedDates(new Set(dateGroups.map(group => group.date)));
  };
  const refresh = () => setRevision(value => value + 1);
  const toggleDate = (date: string) => setExpandedDates(current => {
    const next = new Set(current);
    if (next.has(date)) next.delete(date);
    else next.add(date);
    return next;
  });
  const toggleMonth = (month: string) => setCollapsedMonths(current => {
    const next = new Set(current);
    if (next.has(month)) next.delete(month);
    else next.add(month);
    return next;
  });
  const toggleWeek = (week: string) => setCollapsedWeeks(current => {
    const next = new Set(current);
    if (next.has(week)) next.delete(week);
    else next.add(week);
    return next;
  });
  const workSummaryByDate = new Map<string, DailyWorkSummary[]>();
  for (const summary of data?.dailyWorkSummaries ?? []) {
    const summaries = workSummaryByDate.get(summary.date);
    if (summaries) summaries.push(summary);
    else workSummaryByDate.set(summary.date, [summary]);
  }
  const customerSummaryByDate = new Map<string, { customerId: string; alias: string; name: string; hours: number }[]>();
  const nonBillableHoursByDate = new Map<string, number>();
  for (const entry of data?.items ?? []) {
    if (entry.isNonBillable) {
      nonBillableHoursByDate.set(entry.date, (nonBillableHoursByDate.get(entry.date) ?? 0) + entry.hours);
      continue;
    }
    const summaries = customerSummaryByDate.get(entry.date);
    const existing = summaries?.find(summary => summary.customerId === entry.customerId);
    if (existing) existing.hours = Math.round((existing.hours + entry.hours) * 100) / 100;
    else if (summaries) summaries.push({
      customerId: entry.customerId, alias: entry.customerAlias, name: entry.customerName, hours: entry.hours,
    });
    else customerSummaryByDate.set(entry.date, [{
      customerId: entry.customerId, alias: entry.customerAlias, name: entry.customerName, hours: entry.hours,
    }]);
  }
  for (const summaries of customerSummaryByDate.values()) {
    summaries.sort((left, right) =>
      left.customerId < right.customerId ? -1 : left.customerId > right.customerId ? 1 : 0);
  }
  const workHoursByMonth = new Map<string, number>();
  for (const summary of data?.dailyWorkSummaries ?? []) {
    const month = summary.date.slice(0, 7);
    workHoursByMonth.set(month, (workHoursByMonth.get(month) ?? 0) + summary.hours);
  }

  useEffect(() => {
    let active = true;
    setBusy(true); setLoadError('');
    const query = new URLSearchParams({ from: range.from, to: range.to, dateDirection, includeNonBillable: 'true' });
    if (customerId) query.set('customerId', customerId);
    if (administration && userId || controller && userId) query.set('userId', userId);
    else if (worker) query.set('userId', user.id);
    Promise.all([
      api<Customer[]>('/api/customers?includeInactive=true'),
      api<EntryPage>(`/api/entries/?${query}`),
      administration ? api<User[]>('/api/admin/users?role=Worker')
        : controller ? api<User[]>('/api/controller/workers') : Promise.resolve([]),
    ]).then(([customers, entries, users]) => {
      if (active) {
        setCustomers(customers);
        setData(entries);
        setUsers(users);
        if (controller && !workerSelectionInitialized.current) {
          workerSelectionInitialized.current = true;
          if (users.length === 1) setUserId(current => current || users[0].id);
        }
      }
    }).catch(error => { if (active) { setData(null); setLoadError(message(error)); } })
      .finally(() => { if (active) setBusy(false); });
    return () => { active = false; };
  // Stránkování je dočasně vypnuté. Zachována je prázdná možnost obnovit page/pageSize.
  // }, [range, customerId, userId, page, dateDirection, revision, administration, controller, worker, user.id]);
  }, [range, customerId, userId, dateDirection, revision, administration, controller, worker, user.id]);

  useEffect(() => {
    if (!worker) return;
    let active = true;
    setNonBillableError('');
    api<Entry[]>('/api/entries/non-billable').then(entries => {
      if (active) setNonBillableEntries(entries);
    }).catch(error => {
      if (active) { setNonBillableEntries(null); setNonBillableError(message(error)); }
    });
    return () => { active = false; };
  }, [worker, user.id, revision]);

  useEffect(() => {
    let active = true;
    if (!/^\d{4}-\d{2}$/.test(reportMonth)) {
      setMonthlyCustomers([]);
      setMonthlySummaryBusy(false);
      setMonthlySummaryError('');
      return () => { active = false; };
    }
    const reportRange = monthRange(reportMonth);
    const reportUserId = administration ? userId || user.id : controller ? userId : user.id;
    const query = new URLSearchParams(reportRange);
    if (reportUserId) query.set('userId', reportUserId);
    setMonthlyCustomers([]);
    setMonthlySummaryBusy(true);
    setMonthlySummaryError('');
    api<EntryPage>(`/api/entries/?${query}`).then(result => {
      if (active) setMonthlyCustomers(result.customerSummaries);
    }).catch(error => {
      if (active) {
        setMonthlyCustomers([]);
        setMonthlySummaryError(message(error));
      }
    }).finally(() => { if (active) setMonthlySummaryBusy(false); });
    return () => { active = false; };
  }, [reportMonth, userId, administration, controller, user.id, revision]);

  useEffect(() => {
    let active = true;
    if (!taskRange.from || !taskRange.to || taskRange.to < taskRange.from || controller && !userId) {
      setRangeCustomers([]);
      setRangeSummaryBusy(false);
      setRangeSummaryError('');
      return () => { active = false; };
    }
    const reportUserId = administration ? userId || user.id : controller ? userId : user.id;
    const query = new URLSearchParams({ from: taskRange.from, to: taskRange.to });
    if (reportUserId) query.set('userId', reportUserId);
    setRangeCustomers([]);
    setRangeSummaryBusy(true);
    setRangeSummaryError('');
    api<EntryPage>(`/api/entries/?${query}`).then(result => {
      if (active) setRangeCustomers(result.customerSummaries);
    }).catch(error => {
      if (active) {
        setRangeCustomers([]);
        setRangeSummaryError(message(error));
      }
    }).finally(() => { if (active) setRangeSummaryBusy(false); });
    return () => { active = false; };
  }, [taskRange, userId, administration, controller, user.id, revision]);

  async function remove(entry: Entry) {
    if (!window.confirm(`Smazat výkaz z ${formatDate(entry.date)} (${hours(entry.hours)} h)?`)) return;
    setDeleting(entry.id);
    try {
      await api(`/api/entries/${entry.id}?version=${entry.version}`, 'DELETE');
      if (data?.items.length === 1 && page > 1) setPage(page - 1);
      else refresh();
      notify('Záznam byl smazán.');
    } catch (error) { notify(message(error), true); }
    finally { setDeleting(''); }
  }

  async function exportReport(format: 'pdf' | 'rtf', customerId?: string) {
    const [year, month] = reportMonth.split('-');
    if (controller && !userId) { notify('Nejprve vyberte pracovníka pro export.', true); return; }
    setReportBusy(true);
    const query = new URLSearchParams({ year, month });
    const reportUserId = administration ? userId || user.id : controller ? userId : user.id;
    if (reportUserId) query.set('userId', reportUserId);
    if (customerId) query.set('customerId', customerId);
    try { await downloadReport(query, format); }
    catch (error) { notify(message(error), true); }
    finally { setReportBusy(false); }
  }

  async function exportTaskReport(format: 'pdf' | 'rtf', projectId?: string) {
    if (controller && !userId) { notify('Nejprve vyberte pracovníka pro export.', true); return; }
    setTaskReportBusy(true);
    const query = new URLSearchParams({ from: taskRange.from, to: taskRange.to });
    const reportUserId = administration ? userId || user.id : controller ? userId : user.id;
    if (reportUserId) query.set('userId', reportUserId);
    if (projectId) query.set('customerId', projectId);
    try { await downloadTaskReport(query, format); }
    catch (error) { notify(message(error), true); }
    finally { setTaskReportBusy(false); }
  }

  const rangeReports = [
    { customerId: '', label: 'Celkový výkaz' },
    ...rangeCustomers.map(summary => ({
      customerId: summary.customerId, label: `${summary.alias} – ${summary.name}`,
    })),
  ];

  return <>
    <section className="overview">
      <div className="card stat"><span>Odpracované hodiny</span><strong>{busy ? '…' : data ? hours(data.totalHours) : '—'} <small>h</small></strong><p>Celkem za vybrané období a filtry</p>
        {data && <ul className="stat-breakdown" aria-label="Hodiny podle zákazníka">
          {data.customerSummaries.map(summary => <li className="customer-summary" key={summary.customerId}>
            <span><b>{summary.alias}</b> · {summary.name}</span><strong>{hours(summary.totalHours)} h</strong>
          </li>)}
        </ul>}
      </div>
      <div className="card stat"><span>Počet záznamů</span><strong>{busy ? '…' : data?.count ?? '—'}</strong><p>Všechny stránky přehledu</p>
        {data && <ul className="stat-breakdown" aria-label="Počet záznamů podle zákazníka">
          {data.customerSummaries.map(summary => <li className="customer-summary" key={summary.customerId}>
            <span><b>{summary.alias}</b> · {summary.name}</span><strong>{summary.count} {summary.count === 1 ? 'záznam' : summary.count < 5 ? 'záznamy' : 'záznamů'}</strong>
          </li>)}
        </ul>}
      </div>
      {worker && <div className="card new-entry"><h2>Co jste dnes udělali?</h2><p>Zapište vykonanou práci, ať na nic nezapomenete.</p>
        <button className="btn" onClick={() => { setEditing(null); setShowForm(true); }}>+ Přidat práci</button>
        {nonBillableError && <div className="non-billable-warning" role="alert">
          Nepodařilo se načíst nevykázané estimace: {nonBillableError}{' '}
          <button type="button" onClick={refresh}>Zkusit znovu</button>
        </div>}
        {nonBillableEntries && nonBillableEntries.length > 0 && <details className="non-billable-warning">
          <summary>Máte {nonBillableEntries.length} {nonBillableEntries.length === 1 ? 'nevykázanou položku' :
            nonBillableEntries.length < 5 ? 'nevykázané položky' : 'nevykázaných položek'}, protože se jedná o estimace.</summary>
          <ul>{nonBillableEntries.map(entry => <li key={entry.id}>
            <span>{formatDate(entry.date)} · {entry.customerAlias} · {entry.description} · {hours(entry.hours)} h</span>
            <button type="button" onClick={() => { setEditing(entry); setShowForm(true); }}>Upravit</button>
          </li>)}</ul>
        </details>}
      </div>}
    </section>
    {showForm && <EntryForm key={editing?.id ?? 'new'} entry={editing} customers={customers}
      knownDescriptions={knownDescriptions}
      onClose={() => setShowForm(false)} notify={notify} onSaved={() => { setShowForm(false); refresh(); }} />}
    <section className="card">
      <div className="section-heading"><h2>Výkazy</h2>
        <div className="view-mode-switch" aria-label="Seskupení přehledu">
          <button type="button" className={viewMode === 'month' ? 'selected' : ''} aria-pressed={viewMode === 'month'}
            onClick={() => setViewMode('month')}>Podle dnů</button>
          <button type="button" className={viewMode === 'week' ? 'selected' : ''} aria-pressed={viewMode === 'week'}
            onClick={() => setViewMode('week')}>Podle týdnů</button>
        </div>
        <span className="muted">{administration ? 'Přehled všech pracovníků' : controller ? 'Přehled přiřazených pracovníků' : 'Vaše vlastní záznamy'}</span>
      </div>
      <div className="filters">
        <Field label="Od"><input type="date" required value={range.from} onChange={e => { if (e.target.value) { setRange({ ...range, from: e.target.value }); setPage(1); } }} /></Field>
        <Field label="Do"><input type="date" required value={range.to} onChange={e => { if (e.target.value) { setRange({ ...range, to: e.target.value }); setPage(1); } }} /></Field>
        <Field label="Zákazník"><select value={customerId} onChange={e => { setCustomerId(e.target.value); setPage(1); }}>
          <option value="">Všichni zákazníci</option>{customers.map(c => <option key={c.id} value={c.id}>{c.alias} · {c.name}{!c.active ? ' (neaktivní)' : ''}</option>)}
        </select></Field>
        {(administration || controller) && <Field label="Pracovník"><select value={userId} onChange={e => { setUserId(e.target.value); setPage(1); }}>
          <option value="">{controller ? 'Všichni přiřazení pracovníci' : 'Všichni pracovníci'}</option>{users.map(u => <option key={u.id} value={u.id}>{u.displayName}{!u.active ? ' (neaktivní)' : ''}</option>)}
        </select></Field>}
      </div>
      {loadError && <p role="alert" className="notice error">{loadError} <button className="btn-secondary" onClick={refresh}>Zkusit znovu</button></p>}
      {busy ? <p className="empty" role="status">Načítání záznamů…</p> : data && <>
        {data.items.length === 0 ? <div className="empty"><h3>Zatím žádná práce v přehledu</h3><p>Změňte filtry nebo přidejte první záznam.</p></div> :
          <div className="table-scroll"><table><thead><tr><th scope="col" aria-sort={dateDirection === 'asc' ? 'ascending' : 'descending'}>Datum / alias</th><th>Od–Do</th>{showWorkerColumn && <th>Pracovník</th>}<th>Popis práce</th><th className="numeric">Odpracováno</th><th className="numeric">Extra</th><th>
            <div className="overview-controls">
              <button type="button" className="overview-icon" aria-label={sortLabel} title={sortLabel}
                onClick={() => { setDateDirection(current => current === 'desc' ? 'asc' : 'desc'); setPage(1); }}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d={dateDirection === 'asc' ? 'M12 20V4m-6 6 6-6 6 6' : 'M12 4v16m-6-6 6 6 6-6'} /></svg>
              </button>
              <button type="button" className="overview-icon" aria-label={expandLabel} title={expandLabel}
                aria-expanded={allDatesExpanded} onClick={toggleAllDates}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12h14" />{!allDatesExpanded && <path d="M12 5v14" />}</svg>
              </button>
            </div>
          </th><th className="numeric">Celkem</th></tr></thead>
            {viewMode === 'month' && monthGroups.map(month => (
              <tbody key={month.month}>
                <tr className="month-group-row"><th colSpan={showWorkerColumn ? 8 : 7} scope="rowgroup">
                  <button type="button" className="month-group-toggle"
                    aria-label={`${collapsedMonths.has(month.month) ? 'Rozbalit' : 'Sbalit'} měsíc ${formatMonth(month.month)}`}
                    aria-expanded={!collapsedMonths.has(month.month)} onClick={() => toggleMonth(month.month)}>
                    <span className="month-group-name">
                      <span aria-hidden="true">{collapsedMonths.has(month.month) ? '+' : '−'}</span>
                      {formatMonth(month.month)}
                    </span>
                    <strong>Celkem v měsíci: {hours(workHoursByMonth.get(month.month) ?? 0)} h</strong>
                  </button>
                </th></tr>
                {!collapsedMonths.has(month.month) && month.days.map(day => {
                  const expanded = expandedDates.has(day.date);
                  const entryWord = day.items.length === 1 ? 'záznam' : day.items.length < 5 ? 'záznamy' : 'záznamů';
                  const weekday = formatWeekday(day.date);
                  const workSummaries = workSummaryByDate.get(day.date) ?? [];
                  const customerSummaries = customerSummaryByDate.get(day.date) ?? [];
                  const nonBillableHours = nonBillableHoursByDate.get(day.date);
                  return <Fragment key={day.date}>
                  <tr className="date-group-row"><th colSpan={showWorkerColumn ? 8 : 7}>
                    <button type="button" className="date-group-toggle" aria-expanded={expanded}
                      aria-label={`${expanded ? 'Sbalit' : 'Rozbalit'} záznamy za ${formatDate(day.date)}, ${weekday}${nonBillableHours !== undefined ? `, obsahuje nevykázané položky, nevykázané hodiny: ${hours(nonBillableHours)}` : ''}`}
                      onClick={() => toggleDate(day.date)}>
                      <span>{formatDate(day.date)} · {weekday}</span>
                      <span className="date-group-meta">
                        {nonBillableHours !== undefined && <span className="daily-customer-summary non-billable-day-flag">Obsahuje nevykázané položky - {hours(nonBillableHours)} h</span>}
                        <span className="daily-customer-summaries" aria-label={`Hodiny podle projektu za ${formatDate(day.date)}`}>
                          {customerSummaries.map(summary => <span className="daily-customer-summary"
                            key={summary.customerId} title={summary.name}>
                            <b>{summary.alias}</b> – {hours(summary.hours)} h
                          </span>)}
                        </span>
                        <span className="daily-work-summaries" title="Součet vykázaných hodin všech projektů, včetně Extra hodin a ručních oprav. Projekty se sčítají i při souběhu.">
                          {workSummaries.map(summary => <DailyHoursIndicator key={summary.userId} summary={summary}
                            showWorker={workSummaries.length > 1} />)}
                        </span>
                        <span className="date-group-count">{day.items.length} {entryWord} <span aria-hidden="true">{expanded ? '-' : '+'}</span></span>
                      </span>
                    </button>
                  </th></tr>
                  {expanded && day.items.map(entry => controller
                    ? <ControllerEntryRow key={entry.id} entry={entry} showWorker={showWorkerColumn}
                      onSaved={() => { refresh(); notify('Časy a hodiny byly uloženy.'); }}
                      onExtraSaved={() => { refresh(); notify('Extra hodiny byly uloženy.'); }} />
                    : worker
                      ? <WorkerEntryRow key={entry.id} entry={entry} customers={customers}
                        deleting={deleting === entry.id}
                        onSaved={() => { refresh(); notify('Změny byly uloženy.'); }}
                        onExtraSaved={() => { refresh(); notify('Extra hodiny byly uloženy.'); }}
                        onDelete={() => void remove(entry)} />
                      : <tr key={entry.id} className={entry.isNonBillable ? 'non-billable-row' : undefined}>
                      <td><span className="badge" title={entry.customerName} aria-label={`${entry.customerAlias} – ${entry.customerName}`} tabIndex={0}>{entry.customerAlias}</span>
                        {entry.workOrderNumber &&
                          <small className="entry-order">{entry.workOrderNumber} · {entry.task}</small>}</td><td className="nowrap">{entry.startTime && entry.endTime
                        ? `${entry.startTime.slice(0, 5)}–${entry.endTime.slice(0, 5)}` : <span className="muted">Neuvedeno</span>}</td>
                      {showWorkerColumn && <td>{entry.userName}</td>}
                      <td className="description">{entry.description}<NonBillableLabel entry={entry} /></td>
                      <td className="numeric font-semibold">{entry.calculatedHours === null ? '—' : `${hours(entry.calculatedHours)} h`}</td>
                      <td className="numeric">{hours(entry.extraHours)} h</td><td />
                      <td className="numeric font-semibold">{hours(entry.hours)} h</td>
                    </tr>)}
                  </Fragment>;
                })}
              </tbody>
            ))}
            {viewMode === 'week' && monthWeekGroups.map(month => (
              <tbody key={month.month}>
                <tr className="month-group-row"><th colSpan={showWorkerColumn ? 8 : 7} scope="rowgroup">
                  <button type="button" className="month-group-toggle"
                    aria-label={`${collapsedMonths.has(month.month) ? 'Rozbalit' : 'Sbalit'} měsíc ${formatMonth(month.month)}`}
                    aria-expanded={!collapsedMonths.has(month.month)} onClick={() => toggleMonth(month.month)}>
                    <span className="month-group-name">
                      <span aria-hidden="true">{collapsedMonths.has(month.month) ? '+' : '−'}</span>
                      {formatMonth(month.month)}
                    </span>
                    <strong>Za kalendářní dny v měsíci: {hours(workHoursByMonth.get(month.month) ?? 0)} h</strong>
                  </button>
                </th></tr>
                {!collapsedMonths.has(month.month) && month.weeks.map(week => {
                  const weekHours = (data?.dailyWorkSummaries ?? [])
                    .filter(summary => summary.date >= week.from && summary.date <= week.to)
                    .reduce((total, summary) => total + summary.hours, 0);
                  const weekCustomerMap = new Map<string, { customerId: string; alias: string; name: string; hours: number }>();
                  for (const entry of data?.items ?? []) {
                    if (entry.isNonBillable || entry.date < week.from || entry.date > week.to) continue;
                    const existing = weekCustomerMap.get(entry.customerId);
                    if (existing) existing.hours = Math.round((existing.hours + entry.hours) * 100) / 100;
                    else weekCustomerMap.set(entry.customerId, {
                      customerId: entry.customerId, alias: entry.customerAlias, name: entry.customerName, hours: entry.hours,
                    });
                  }
                  const weekCustomers = [...weekCustomerMap.values()].sort((left, right) =>
                    left.customerId < right.customerId ? -1 : left.customerId > right.customerId ? 1 : 0);
                  const label = formatWeekRange(week.from, week.to);
                  const collapsed = collapsedWeeks.has(week.week);
                  return <Fragment key={week.week}>
                    <tr className="month-group-row week-group-row"><th colSpan={showWorkerColumn ? 8 : 7} scope="rowgroup">
                      <button type="button" className="month-group-toggle"
                        aria-label={`${collapsed ? 'Rozbalit' : 'Sbalit'} týden ${label}`}
                        aria-expanded={!collapsed} onClick={() => toggleWeek(week.week)}>
                        <span className="month-group-name">
                          <span aria-hidden="true">{collapsed ? '+' : '−'}</span>
                          Týden {label}
                        </span>
                        <span className="week-group-summary">
                          {weekCustomers.map(summary => <span className="daily-customer-summary"
                            key={summary.customerId} title={summary.name}>
                            <b>{summary.alias}</b> – {hours(summary.hours)} h
                          </span>)}
                          <strong>Celkem v týdnu: {hours(weekHours)} h</strong>
                        </span>
                      </button>
                    </th></tr>
                    {!collapsed && week.days.map(day => {
                      const expanded = expandedDates.has(day.date);
                      const entryWord = day.items.length === 1 ? 'záznam' : day.items.length < 5 ? 'záznamy' : 'záznamů';
                      const weekday = formatWeekday(day.date);
                      const workSummaries = workSummaryByDate.get(day.date) ?? [];
                      const customerSummaries = customerSummaryByDate.get(day.date) ?? [];
                      const nonBillableHours = nonBillableHoursByDate.get(day.date);
                      return <Fragment key={day.date}>
                        <tr className="date-group-row"><th colSpan={showWorkerColumn ? 8 : 7}>
                          <button type="button" className="date-group-toggle" aria-expanded={expanded}
                            aria-label={`${expanded ? 'Sbalit' : 'Rozbalit'} záznamy za ${formatDate(day.date)}, ${weekday}${nonBillableHours !== undefined ? `, obsahuje nevykázané položky, nevykázané hodiny: ${hours(nonBillableHours)}` : ''}`}
                            onClick={() => toggleDate(day.date)}>
                            <span>{formatDate(day.date)} · {weekday}</span>
                            <span className="date-group-meta">
                              {nonBillableHours !== undefined && <span className="daily-customer-summary non-billable-day-flag">Obsahuje nevykázané položky - {hours(nonBillableHours)} h</span>}
                              <span className="daily-customer-summaries" aria-label={`Hodiny podle projektu za ${formatDate(day.date)}`}>
                                {customerSummaries.map(summary => <span className="daily-customer-summary"
                                  key={summary.customerId} title={summary.name}>
                                  <b>{summary.alias}</b> – {hours(summary.hours)} h
                                </span>)}
                              </span>
                              <span className="daily-work-summaries">
                                {workSummaries.map(summary => <DailyHoursIndicator key={summary.userId} summary={summary}
                                  showWorker={workSummaries.length > 1} />)}
                              </span>
                              <span className="date-group-count">{day.items.length} {entryWord} <span aria-hidden="true">{expanded ? '-' : '+'}</span></span>
                            </span>
                          </button>
                        </th></tr>
                        {expanded && day.items.map(entry => controller
                          ? <ControllerEntryRow key={entry.id} entry={entry} showWorker={showWorkerColumn}
                            onSaved={() => { refresh(); notify('Časy a hodiny byly uloženy.'); }}
                            onExtraSaved={() => { refresh(); notify('Extra hodiny byly uloženy.'); }} />
                          : worker
                            ? <WorkerEntryRow key={entry.id} entry={entry} customers={customers}
                              deleting={deleting === entry.id}
                              onSaved={() => { refresh(); notify('Změny byly uloženy.'); }}
                              onExtraSaved={() => { refresh(); notify('Extra hodiny byly uloženy.'); }}
                              onDelete={() => void remove(entry)} />
                            : <tr key={entry.id} className={entry.isNonBillable ? 'non-billable-row' : undefined}>
                              <td><span className="badge" title={entry.customerName} aria-label={`${entry.customerAlias} – ${entry.customerName}`} tabIndex={0}>{entry.customerAlias}</span>
                                {entry.workOrderNumber &&
                                  <small className="entry-order">{entry.workOrderNumber} · {entry.task}</small>}</td>
                              <td className="nowrap">{entry.startTime && entry.endTime ? `${entry.startTime.slice(0, 5)}–${entry.endTime.slice(0, 5)}` : <span className="muted">Neuvedeno</span>}</td>
                              {showWorkerColumn && <td>{entry.userName}</td>}
                              <td className="description">{entry.description}<NonBillableLabel entry={entry} /></td>
                              <td className="numeric font-semibold">{entry.calculatedHours === null ? '—' : `${hours(entry.calculatedHours)} h`}</td>
                              <td className="numeric">{hours(entry.extraHours)} h</td><td />
                              <td className="numeric font-semibold">{hours(entry.hours)} h</td>
                            </tr>)}
                      </Fragment>;
                    })}
                  </Fragment>;
                })}
              </tbody>
            ))}</table></div>}
        {/* Stránkování je dočasně vypnuté.
            Budoucí návrat: Předchozí/Další a indikátor stránky lze obnovit zde
            z page/pageSize EntryPage a setPage. */}
      </>}
    </section>
    <section className="card export-card"><div><h2>Měsíční výkaz</h2>
      <p className="muted">Exportuje vybraný měsíc.
        {administration && !userId ? ' Pro export cizího výkazu vyberte pracovníka; jinak se exportuje váš vlastní.' : ''}
        {controller && !userId ? ' Pro export vyberte přiřazeného pracovníka.' : ''}</p>
    </div><Field label="Měsíc výkazu"><input type="month" required min="2000-01" max="2100-12" value={reportMonth} onChange={e => setReportMonth(e.target.value)} /></Field>
      <div className="report-actions">
        {[{ customerId: '', label: 'Celkový výkaz' }, ...monthlyCustomers.map(summary => ({
          customerId: summary.customerId, label: `${summary.alias} – ${summary.name}`,
        }))].map(report => <div className="report-option" key={report.customerId}>
          <span>{report.label}</span>
          {(['pdf', 'rtf'] as const).map(format => <button className="btn-secondary" key={format}
            aria-label={`Stáhnout ${format.toUpperCase()} – ${report.label}`}
            disabled={reportBusy || !reportMonth || monthlySummaryBusy && !!report.customerId || controller && !userId}
            onClick={() => void exportReport(format, report.customerId || undefined)}>
            {format.toUpperCase()}
          </button>)}
        </div>)}
      </div>
      {monthlySummaryBusy && <span className="muted" role="status">Načítání zákazníků pro export…</span>}
      {monthlySummaryError && <p className="notice error" role="alert">{monthlySummaryError}</p>}
    </section>
    <section className="card export-card"><div><h2>Úkolový výkaz podle dnů a objednávek</h2>
      <p className="muted">Obsahuje stejné záznamy nejprve po dnech a poté hodinově podle objednávek a úkolů, bez časů Od–Do.
        Stejné položky v jednom dni a úkolu se sloučí a jejich hodiny se sečtou. Výchozí období je 1. prosinec až dnes.
        Celkový výkaz lze stáhnout i zvlášť pro každý projekt.
        {administration && !userId ? ' Pro cizího pracovníka nejprve vyberte pracovníka.' : ''}
        {controller && !userId ? ' Pro export vyberte přiřazeného pracovníka.' : ''}</p>
    </div><Field label="Výkaz od"><input type="date" required min="2000-01-01" max={today()}
      value={taskRange.from} onChange={event => setTaskRange({ ...taskRange, from: event.target.value })} /></Field>
      <Field label="Výkaz do"><input type="date" required min={taskRange.from} max={today()}
        value={taskRange.to} onChange={event => setTaskRange({ ...taskRange, to: event.target.value })} /></Field>
      <div className="report-actions">
        {rangeReports.map(report => <div className="report-option" key={report.customerId}>
          <span>{report.label}</span>
          {(['pdf', 'rtf'] as const).map(format => <button className="btn-secondary" key={format}
            aria-label={report.customerId
              ? `Stáhnout úkolový výkaz ${format.toUpperCase()} – ${report.label}`
              : `Stáhnout úkolový výkaz ${format.toUpperCase()}`}
            disabled={taskReportBusy || !taskRange.from || !taskRange.to || taskRange.to < taskRange.from ||
              rangeSummaryBusy && !!report.customerId || controller && !userId}
            onClick={() => void exportTaskReport(format, report.customerId || undefined)}>
            {format.toUpperCase()}
          </button>)}
        </div>)}
      </div>
      {rangeSummaryBusy && <span className="muted" role="status">Načítání projektů pro výkaz…</span>}
      {rangeSummaryError && <p className="notice error" role="alert">{rangeSummaryError}</p>}
    </section>
  </>;
}

function DailyHoursIndicator({ summary, showWorker }: { summary: DailyWorkSummary; showWorker: boolean }) {
  const state = dailyHoursState(summary.hours);
  const stateLabel = state === 'red' ? 'překročen limit' : state === 'amber' ? 'blíží se limitu' : 'v limitu';
  const progress = dailyHoursProgress(summary.hours);
  return <span className="daily-hours-indicator" data-state={state} role="img"
    aria-label={`${summary.userName}: ${hours(summary.hours)} / 24 h, ${stateLabel}`}>
    {showWorker && <span className="daily-hours-worker">{summary.userName}</span>}
    <svg className="daily-hours-dial" viewBox="0 0 36 36" aria-hidden="true">
      <circle className="daily-hours-dial-track" cx="18" cy="18" r="15.9" />
      <circle className="daily-hours-dial-progress" cx="18" cy="18" r="15.9"
        strokeDasharray={`${progress} 100`} />
    </svg>
    <strong>{hours(summary.hours)} / 24 h</strong>
  </span>;
}

function NonBillableLabel({ entry }: { entry: Entry }) {
  return entry.isNonBillable ? <span className="non-billable-label">Nefakturovat – nezapočítává se</span> : null;
}

function ControllerEntryRow({ entry, showWorker, onSaved, onExtraSaved }: {
  entry: Entry; showWorker: boolean; onSaved: () => void; onExtraSaved: () => void;
}) {
  const [editingTime, setEditingTime] = useState(false);
  const [editingExtra, setEditingExtra] = useState(false);
  const [startTime, setStartTime] = useState(entry.startTime?.slice(0, 5) ?? '');
  const [endTime, setEndTime] = useState(entry.endTime?.slice(0, 5) ?? '');
  const [extraHours, setExtraHours] = useState(String(entry.extraHours));
  const [timeBusy, setTimeBusy] = useState(false);
  const [extraBusy, setExtraBusy] = useState(false);
  const [timeError, setTimeError] = useState('');
  const [extraError, setExtraError] = useState('');
  const workedHours = calculatedHours(startTime, endTime);
  const extra = Number(extraHours.replace(',', '.'));
  const updatedTotal = entry.hours - entry.extraHours + extra;
  const validExtra = Number.isFinite(extra) && extra >= 0 && extra <= 24 &&
    Math.round(extra * 100) === extra * 100 && updatedTotal > 0 && updatedTotal <= 24;
  const validTime = workedHours !== null && workedHours > 0 &&
    workedHours + entry.extraHours <= 24;

  async function saveTime() {
    if (!validTime) return;
    setTimeBusy(true);
    setTimeError('');
    try {
      await api(`/api/entries/${entry.id}/controller-time`, 'PUT', {
        startTime, endTime, version: entry.version,
      });
      setEditingTime(false);
      onSaved();
    } catch (error) {
      setTimeError(message(error));
    } finally {
      setTimeBusy(false);
    }
  }

  async function saveExtra() {
    if (!validExtra) return;
    setExtraBusy(true);
    setExtraError('');
    try {
      await api(`/api/entries/${entry.id}/extra`, 'PUT', {
        extraHours: extra, version: entry.version,
      });
      setEditingExtra(false);
      onExtraSaved();
    } catch (error) {
      setExtraError(message(error));
    } finally {
      setExtraBusy(false);
    }
  }

  function cancelTime() {
    setStartTime(entry.startTime?.slice(0, 5) ?? '');
    setEndTime(entry.endTime?.slice(0, 5) ?? '');
    setTimeError('');
    setEditingTime(false);
  }

  function cancelExtra() {
    setExtraHours(String(entry.extraHours));
    setExtraError('');
    setEditingExtra(false);
  }

  function handleKeyDown(event: ReactKeyboardEvent<HTMLTableRowElement>) {
    if (event.key === 'Enter' && editingTime &&
      (event.target as HTMLElement).closest('.inline-time-editor')) {
      event.preventDefault();
      void saveTime();
    } else if (event.key === 'Enter' && editingExtra &&
      (event.target as HTMLElement).closest('.inline-extra-editor')) {
      event.preventDefault();
      void saveExtra();
    } else if (event.key === 'Escape') {
      event.preventDefault();
      if (editingTime) cancelTime();
      if (editingExtra) cancelExtra();
    }
  }

  return <>
    <tr onKeyDown={handleKeyDown} className={entry.isNonBillable ? 'non-billable-row' : undefined}>
      <td><span className="badge" title={entry.customerName} aria-label={`${entry.customerAlias} – ${entry.customerName}`} tabIndex={0}>{entry.customerAlias}</span>
        {entry.workOrderNumber &&
          <small className="entry-order">{entry.workOrderNumber} · {entry.task}</small>}</td>
      <td className="nowrap">{editingTime
        ? <span className="inline-time-editor">
          <label className="sr-only" htmlFor={`start-${entry.id}`}>Od</label>
          <input id={`start-${entry.id}`} aria-label={`Od, ${entry.description}`} type="time" step="60" required value={startTime}
            onChange={event => setStartTime(event.target.value)} />
          <span aria-hidden="true">–</span>
          <label className="sr-only" htmlFor={`end-${entry.id}`}>Do</label>
          <input id={`end-${entry.id}`} aria-label={`Do, ${entry.description}`} type="time" step="60" required value={endTime}
            onChange={event => setEndTime(event.target.value)} />
        </span>
        : <button type="button" className="inline-time-button" aria-label={`Upravit čas od-do, ${entry.description}`}
          title="Kliknutím upravíte čas Od–Do a přepočítáte odpracované hodiny."
          disabled={editingExtra}
          onClick={() => { setTimeError(''); setEditingTime(true); }}>
          {entry.startTime && entry.endTime
            ? `${entry.startTime.slice(0, 5)}–${entry.endTime.slice(0, 5)}` : 'Neuvedeno'}
        </button>}</td>
      {showWorker && <td>{entry.userName}</td>}
      <td className="description">{entry.description}<NonBillableLabel entry={entry} /></td>
      <td className="numeric font-semibold">{(editingTime ? workedHours : entry.calculatedHours) === null
        ? '—' : `${hours(editingTime ? workedHours! : entry.calculatedHours!)} h`}</td>
      <td className="numeric">{editingExtra
        ? <span className="inline-extra-editor">
          <input aria-label={`Extra hodiny, ${entry.description}`} type="number" min="0" max="24" step="0.01"
            value={extraHours} onChange={event => setExtraHours(event.target.value)}
            disabled={extraBusy} />
          <button type="button" disabled={extraBusy || !validExtra} onClick={() => void saveExtra()}>
            {extraBusy ? 'Ukládání…' : 'Uložit'}
          </button>
          <button type="button" disabled={extraBusy} onClick={cancelExtra}>Zrušit</button>
          {extraError && <span role="alert" className="block text-left">{extraError}</span>}
        </span>
        : <button type="button" className="inline-extra-button" aria-label={`Upravit Extra, ${entry.description}`}
          disabled={editingTime} onClick={() => { setExtraError(''); setEditingExtra(true); }}>
          {hours(entry.extraHours)} h
        </button>}</td>
      <td>{editingTime && <div className="row-actions">
        <button type="button" disabled={timeBusy || !validTime} onClick={() => void saveTime()}>
          {timeBusy ? 'Ukládání…' : 'Uložit časy'}
        </button>
        <button type="button" disabled={timeBusy} onClick={cancelTime}>Zrušit</button>
        {timeError && <span role="alert" className="basis-full">{timeError}</span>}
      </div>}</td>
      <td className="numeric font-semibold">{editingTime && validTime
        ? `${hours(workedHours! + entry.extraHours)} h` : `${hours(entry.hours)} h`}</td>
    </tr>
    {timeError && <tr className="inline-edit-error"><td colSpan={showWorker ? 8 : 7} role="alert">{timeError}</td></tr>}
  </>;
}

function WorkerEntryRow({ entry, customers, deleting, onSaved, onExtraSaved, onDelete }: {
  entry: Entry; customers: Customer[]; deleting: boolean;
  onSaved: () => void; onExtraSaved: () => void; onDelete: () => void;
}) {
  const [editing, setEditing] = useState(false);
  const [date, setDate] = useState(entry.date);
  const [customerId, setCustomerId] = useState(entry.customerId);
  const [description, setDescription] = useState(entry.description);
  const [isNonBillable, setIsNonBillable] = useState(entry.isNonBillable);
  const [startTime, setStartTime] = useState(entry.startTime?.slice(0, 5) ?? '');
  const [endTime, setEndTime] = useState(entry.endTime?.slice(0, 5) ?? '');
  const [editingExtra, setEditingExtra] = useState(false);
  const [extraHours, setExtraHours] = useState(String(entry.extraHours));
  const [busy, setBusy] = useState(false);
  const [extraBusy, setExtraBusy] = useState(false);
  const [error, setError] = useState('');
  const [extraError, setExtraError] = useState('');
  const duration = calculatedHours(startTime, endTime);
  const extra = Number(extraHours.replace(',', '.'));
  const previewExtraTotal = entry.hours - entry.extraHours + extra;
  const validExtra = Number.isFinite(extra) && extra >= 0 && extra <= 24 &&
    Math.round(extra * 100) === extra * 100 && previewExtraTotal > 0 && previewExtraTotal <= 24;
  const total = duration === null ? null : Math.round((duration + entry.extraHours) * 100) / 100;
  const timeChanged = startTime !== (entry.startTime?.slice(0, 5) ?? '') || endTime !== (entry.endTime?.slice(0, 5) ?? '');
  const availableCustomers = customers.some(customer => customer.id === entry.customerId)
    ? customers
    : [...customers, { id: entry.customerId, name: entry.customerName, officialName: null,
      alias: entry.customerAlias, active: entry.customerActive }];

  async function save() {
    if (total === null || total <= 0 || total > 24 || !description.trim() || !customerId) return;
    setBusy(true);
    setError('');
    try {
      await api(`/api/entries/${entry.id}`, 'PUT', {
        date, customerId, description, hours: total, version: entry.version, startTime, endTime,
        extraHours: entry.extraHours, workOrderId: entry.workOrderId, isNonBillable,
      });
      setEditing(false);
      onSaved();
    } catch (saveError) {
      setError(message(saveError));
    } finally {
      setBusy(false);
    }
  }

  async function saveExtra() {
    if (!validExtra) return;
    setExtraBusy(true);
    setExtraError('');
    try {
      await api(`/api/entries/${entry.id}/extra`, 'PUT', {
        extraHours: extra, version: entry.version,
      });
      setEditingExtra(false);
      onExtraSaved();
    } catch (saveError) {
      setExtraError(message(saveError));
    } finally {
      setExtraBusy(false);
    }
  }

  function cancelExtra() {
    setExtraHours(String(entry.extraHours));
    setExtraError('');
    setEditingExtra(false);
  }

  function cancel() {
    setDate(entry.date);
    setCustomerId(entry.customerId);
    setDescription(entry.description);
    setIsNonBillable(entry.isNonBillable);
    setStartTime(entry.startTime?.slice(0, 5) ?? '');
    setEndTime(entry.endTime?.slice(0, 5) ?? '');
    setError('');
    setEditing(false);
  }

  function handleKeyDown(event: ReactKeyboardEvent<HTMLTableRowElement>) {
    if (editingExtra && (event.target as HTMLElement).closest('.inline-extra-editor')) {
      if (event.key === 'Enter') {
        event.preventDefault();
        void saveExtra();
        return;
      }
      if (event.key === 'Escape') {
        event.preventDefault();
        cancelExtra();
        return;
      }
    }
    if (!editing) return;
    if (event.key === 'Enter' && ((event.target as HTMLElement).tagName !== 'TEXTAREA' || !event.shiftKey)) {
      event.preventDefault();
      void save();
    } else if (event.key === 'Escape') {
      event.preventDefault();
      cancel();
    }
  }

  return <>
    <tr onKeyDown={handleKeyDown} className={entry.isNonBillable ? 'non-billable-row' : undefined}>
      <td>{editing ? <>
        <select aria-label={`Zákazník, ${entry.description}`} value={customerId}
          onChange={event => setCustomerId(event.target.value)}>
          {availableCustomers.filter(customer => customer.active || customer.id === entry.customerId)
            .map(customer => <option key={customer.id} value={customer.id}>
              {customer.alias} · {customer.name}{!customer.active ? ' (neaktivní)' : ''}
            </option>)}
        </select>
        <label className="inline-non-billable"><input type="checkbox" checked={isNonBillable}
          onChange={event => setIsNonBillable(event.target.checked)} /> Nefakturovat</label>
        <input aria-label={`Datum práce, ${entry.description}`} type="date" min="2000-01-01" max={today()} value={date}
          onChange={event => setDate(event.target.value)} />
      </> : <><span className="badge" title={entry.customerName}
        aria-label={`${entry.customerAlias} – ${entry.customerName}`} tabIndex={0}>{entry.customerAlias}</span>
        {entry.workOrderNumber &&
          <small className="entry-order">{entry.workOrderNumber} · {entry.task}</small>}</>}</td>
      <td className="nowrap">{editing
        ? <span className="inline-time-editor">
          <label className="sr-only" htmlFor={`worker-start-${entry.id}`}>Od</label>
          <input id={`worker-start-${entry.id}`} aria-label={`Od, ${entry.description}`} type="time" step="60" required value={startTime}
            onChange={event => setStartTime(event.target.value)} />
          <span aria-hidden="true">–</span>
          <label className="sr-only" htmlFor={`worker-end-${entry.id}`}>Do</label>
          <input id={`worker-end-${entry.id}`} aria-label={`Do, ${entry.description}`} type="time" step="60" required value={endTime}
            onChange={event => setEndTime(event.target.value)} />
        </span>
        : <span className="inline-time-button">{entry.startTime && entry.endTime
          ? `${entry.startTime.slice(0, 5)}–${entry.endTime.slice(0, 5)}` : 'Neuvedeno'}</span>}</td>
      <td className="description">{editing
        ? <textarea aria-label={`Popis práce, ${entry.description}`} rows={2} maxLength={2000} value={description}
          onChange={event => setDescription(event.target.value)} />
        : entry.description}<NonBillableLabel entry={entry} /></td>
      <td className="numeric font-semibold">{duration === null ? '—' : `${hours(duration)} h`}</td>
      <td className="numeric">{editingExtra
        ? <span className="inline-extra-editor">
          <input aria-label={`Extra hodiny, ${entry.description}`} type="number" min="0" max="24" step="0.01"
            value={extraHours} onChange={event => setExtraHours(event.target.value)} disabled={extraBusy} />
          <button type="button" disabled={extraBusy || !validExtra} onClick={() => void saveExtra()}>
            {extraBusy ? 'Ukládání…' : 'Uložit'}
          </button>
          <button type="button" disabled={extraBusy} onClick={cancelExtra}>Zrušit</button>
          {extraError && <span role="alert" className="block text-left">{extraError}</span>}
        </span>
        : <button type="button" className="inline-extra-button" aria-label={`Upravit Extra, ${entry.description}`}
          disabled={editing} onClick={() => { setExtraError(''); setEditingExtra(true); }}>
          {hours(entry.extraHours)} h
        </button>}</td>
      <td><div className="row-actions">
        {editing ? <>
          <button type="button" disabled={busy || total === null || total <= 0 || total > 24 || !description.trim()}
            onClick={() => void save()}>{busy ? 'Ukládání…' : 'Uložit'}</button>
          <button type="button" disabled={busy} onClick={cancel}>Zrušit</button>
        </> : <>
          <button type="button" disabled={editingExtra} onClick={() => { cancel(); setEditing(true); }}>Upravit řádek</button>
          <button type="button" className="danger-text" disabled={deleting} onClick={onDelete}>Smazat</button>
        </>}
      </div></td>
      <td className="numeric font-semibold">{editing && timeChanged && total !== null ? `${hours(total)} h` : `${hours(entry.hours)} h`}</td>
    </tr>
    {editing && error && <tr className="inline-edit-error"><td colSpan={7} role="alert">{error}</td></tr>}
  </>;
}

function EntryForm({ entry, customers, knownDescriptions, onClose, onSaved, notify }: {
  entry: Entry | null; customers: Customer[]; knownDescriptions: string[];
  onClose: () => void; onSaved: () => void; notify: Notify;
}) {
  const [date, setDate] = useState(entry?.date ?? today());
  const [isNonBillable, setIsNonBillable] = useState(entry?.isNonBillable ?? false);
  const [customerId, setCustomerId] = useState(entry?.customerId ?? '');
  const [description, setDescription] = useState(entry?.description ?? '');
  const [startTime, setStartTime] = useState(entry?.startTime?.slice(0, 5) ?? '');
  const [endTime, setEndTime] = useState(entry?.endTime?.slice(0, 5) ?? '');
  const [extraHours, setExtraHours] = useState(String(entry?.extraHours ?? 0));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [descriptionSuggestions, setDescriptionSuggestions] = useState<string[]>([]);
  const [suggestionError, setSuggestionError] = useState('');
  const [suggestionRetry, setSuggestionRetry] = useState(0);
  const [suggestionsOpen, setSuggestionsOpen] = useState(false);
  const [activeSuggestion, setActiveSuggestion] = useState(-1);
  const descriptionId = useId();
  const suggestionsId = useId();
  const duration = calculatedHours(startTime, endTime);
  const extra = Number(extraHours);
  const validExtra = Number.isFinite(extra) && extra >= 0 && extra <= 24 && Math.round(extra * 100) === extra * 100;
  const total = duration === null || !validExtra ? null : Math.round((duration + extra) * 100) / 100;
  const hasManualCorrection = entry && duration !== null && total !== null && entry.hours !== total;
  const availableCustomers = entry && !customers.some(customer => customer.id === entry.customerId)
    ? [...customers, { id: entry.customerId, name: entry.customerName, alias: entry.customerAlias, active: entry.customerActive }]
    : customers;
  const options = availableCustomers.filter(c => c.active || c.id === entry?.customerId);
  const visibleSuggestions = mergeDescriptionSuggestions(
    descriptionSuggestions,
    knownDescriptions,
    description,
  );
  const showSuggestions = !entry && suggestionsOpen && visibleSuggestions.length > 0;
  useEffect(() => {
    if (entry) return;
    let active = true;
    const query = description.trim();
    const fallbackSuggestions = mergeDescriptionSuggestions([], knownDescriptions, query);
    setSuggestionError('');
    setActiveSuggestion(-1);
    const timeout = window.setTimeout(async () => {
      try {
        const path = query
          ? `/api/entries/description-suggestions?query=${encodeURIComponent(query)}`
          : '/api/entries/description-suggestions';
        const suggestions = await api<string[]>(path);
        if (active) {
          setDescriptionSuggestions(suggestions);
        }
      } catch {
        if (active) setSuggestionError(fallbackSuggestions.length
          ? 'Zobrazuji návrhy z aktuálního přehledu. Načtení novější historie se nepodařilo.'
          : 'Našeptávač se nepodařilo načíst. Popis můžete zadat ručně.');
      }
    }, 180);
    return () => {
      active = false;
      window.clearTimeout(timeout);
    };
  }, [description, entry, knownDescriptions, suggestionRetry]);

  function chooseSuggestion(suggestion: string) {
    setDescription(suggestion);
    setSuggestionsOpen(false);
    setActiveSuggestion(-1);
  }

  function handleDescriptionKeyDown(event: ReactKeyboardEvent<HTMLTextAreaElement>) {
    if (!showSuggestions) {
      if (event.key === 'ArrowDown' && visibleSuggestions.length > 0) {
        event.preventDefault();
        setSuggestionsOpen(true);
        setActiveSuggestion(0);
      }
      return;
    }
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setActiveSuggestion(index => (index + 1) % visibleSuggestions.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setActiveSuggestion(index => index <= 0 ? visibleSuggestions.length - 1 : index - 1);
    } else if (event.key === 'Enter' && activeSuggestion >= 0) {
      event.preventDefault();
      chooseSuggestion(visibleSuggestions[activeSuggestion]);
    } else if (event.key === 'Escape') {
      setSuggestionsOpen(false);
      setActiveSuggestion(-1);
    }
  }

  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError('');
    try {
      await api(entry ? `/api/entries/${entry.id}` : '/api/entries/', entry ? 'PUT' : 'POST',
        { date, customerId, description, hours: total, version: entry?.version, startTime, endTime,
          extraHours: extra, workOrderId: entry?.workOrderId ?? null, isNonBillable });
      notify(entry ? 'Změny byly uloženy.' : 'Práce byla zapsána.'); onSaved();
    } catch (error) { setError(message(error)); }
    finally { setBusy(false); }
  }
  return <div className="card entry-form">
    <div className="section-heading"><h2>{entry ? 'Upravit záznam' : 'Nový záznam práce'}</h2><button type="button" className="btn-secondary" onClick={onClose}>Zavřít</button></div>
    {error && <p className="notice error" role="alert">{error}</p>}
    {!options.length && <p className="notice">Nejsou dostupní zákazníci. Požádejte administrátora o jejich přidání.</p>}
    <form onSubmit={submit}>
      <div className="filters">
        <div className="entry-date-and-billing">
          <label className="entry-non-billable"><input type="checkbox" checked={isNonBillable}
            onChange={event => setIsNonBillable(event.target.checked)} /> Nefakturovat</label>
          <Field label="Datum práce"><input type="date" min="2000-01-01" max={today()} value={date} required onChange={e => setDate(e.target.value)} /></Field>
        </div>
        <Field label="Zákazník"><select value={customerId} required onChange={e => setCustomerId(e.target.value)}>
          <option value="">Vyberte zákazníka</option>{options.map(c => <option key={c.id} value={c.id}>{c.alias} · {c.name}{!c.active ? ' (neaktivní, historická vazba)' : ''}</option>)}
        </select></Field>
        <Field label="Od"><input type="time" step="60" required value={startTime} onChange={e => setStartTime(e.target.value)} /></Field>
        <Field label="Do"><input type="time" step="60" required value={endTime} onChange={e => setEndTime(e.target.value)} /></Field>
        <Field label="Odpracované hodiny"><output className="block rounded-lg bg-slate-50 px-3 py-2.5 text-sm text-slate-700">
          {duration === null ? 'Zadejte čas konce po začátku' : `${hours(duration)} h`}</output></Field>
        <Field label="Extra hodiny"><input type="number" min="0" max="24" step="0.01" required value={extraHours}
          onChange={event => setExtraHours(event.target.value)} /></Field>
        <Field label="Celkem"><output className="block rounded-lg bg-teal-50 px-3 py-2.5 text-sm font-semibold text-teal-900">
          {total === null ? 'Zkontrolujte časy a extra hodiny' : `${hours(total)} h`}</output></Field>
      </div>
      {hasManualCorrection && <p className="muted text-sm">
        Výkaz má ruční opravu na {hours(entry.hours)} h. Změna času nebo extra hodin přepočítá Celkem.
      </p>}
      <div className="field">
        <label htmlFor={descriptionId}>Popis vykonané práce</label>
        <div className="description-autocomplete">
        <textarea id={descriptionId} rows={3} maxLength={2000} required value={description}
          onChange={e => setDescription(e.target.value)}
          onFocus={() => setSuggestionsOpen(true)}
          onBlur={() => setSuggestionsOpen(false)}
          onKeyDown={handleDescriptionKeyDown}
          role="combobox" aria-autocomplete="list" aria-expanded={showSuggestions}
          aria-controls={suggestionsId}
          aria-activedescendant={showSuggestions && activeSuggestion >= 0
            ? `${suggestionsId}-option-${activeSuggestion}` : undefined}
          placeholder="Co jste pro zákazníka udělali?" />
        {suggestionError && <p className="suggestion-status" role="status">
          <span>{suggestionError}</span>
          <button type="button" onClick={() => setSuggestionRetry(value => value + 1)}>Zkusit znovu</button>
        </p>}
        {showSuggestions && <div id={suggestionsId} className="description-suggestions" role="listbox"
          aria-label="Nedávné popisy práce">
          {visibleSuggestions.map((suggestion, index) => <button key={suggestion} type="button" role="option"
            id={`${suggestionsId}-option-${index}`} aria-selected={activeSuggestion === index}
            className={activeSuggestion === index ? 'active' : ''}
            onPointerDown={event => event.preventDefault()}
            onClick={() => chooseSuggestion(suggestion)}>{suggestion}</button>)}
        </div>}
        </div>
      </div>
      <button className="btn" disabled={busy || !options.length ||
        total === null || total <= 0 || total > 24}>{busy ? 'Ukládání…' : 'Uložit záznam'}</button>
    </form>
  </div>;
}

function Customers({ notify }: { notify: Notify }) {
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [editing, setEditing] = useState<Customer | null>(null);
  const [name, setName] = useState('');
  const [officialName, setOfficialName] = useState('');
  const [alias, setAlias] = useState('');
  const [active, setActive] = useState(true);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const load = useCallback(async () => {
    setLoading(true);
    try { setCustomers(await api<Customer[]>('/api/customers?includeInactive=true')); setError(''); }
    catch (error) { setError(message(error)); }
    finally { setLoading(false); }
  }, []);
  useEffect(() => { void load(); }, [load]);
  function reset() { setEditing(null); setName(''); setOfficialName(''); setAlias(''); setActive(true); }
  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true);
    try {
      await api(editing ? `/api/admin/customers/${editing.id}` : '/api/admin/customers',
        editing ? 'PUT' : 'POST', { name, officialName, alias, active });
      reset(); notify('Zákazník byl uložen.'); await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  return <div className="admin-grid"><form className="card" onSubmit={submit}>
    <h2>{editing ? 'Upravit zákazníka' : 'Přidat zákazníka'}</h2>
    <Field label="Název"><input required maxLength={200} value={name} onChange={e => setName(e.target.value)} placeholder="Vzorová firma" /></Field>
    <Field label="Oficiální název"><input maxLength={200} value={officialName} onChange={e => setOfficialName(e.target.value)} placeholder="Vzorová firma s.r.o." /></Field>
    <p className="muted text-sm">Volitelné; dokud jej nevyplníte, použije se v PDF a RTF název zákazníka.</p>
    <Field label="Jedinečný alias"><input required maxLength={20} value={alias} onChange={e => setAlias(e.target.value)} placeholder="G" /></Field>
    <label className="checkbox"><input type="checkbox" checked={active} onChange={e => setActive(e.target.checked)} /> Aktivní zákazník</label>
    <p className="muted text-sm">Neaktivní zákazník se nenabízí pro novou práci. Historické záznamy zůstávají zachovány. Změna názvu či aliasu se projeví i v přehledech historie.</p>
    <div className="row-actions"><button className="btn" disabled={busy}>Uložit</button>{editing && <button type="button" className="btn-secondary" onClick={reset}>Zrušit úpravu</button>}</div>
  </form><section className="card"><h2>Seznam zákazníků</h2>
    {error && <p role="alert" className="notice error">{error} <button onClick={() => void load()}>Zkusit znovu</button></p>}
    {loading ? <p role="status">Načítání…</p> : customers.length === 0 ? <p className="empty">Přidejte prvního zákazníka.</p> :
      customers.map(c => <div className="list-row" key={c.id}><span className="badge">{c.alias}</span>
        <div className="grow"><strong>{c.name}</strong>{c.officialName && <small>{c.officialName}</small>}<small>{c.active ? 'Aktivní' : 'Neaktivní'}</small></div>
        <button className="btn-secondary" onClick={() => { setEditing(c); setName(c.name); setOfficialName(c.officialName ?? ''); setAlias(c.alias); setActive(c.active); }}>Upravit</button></div>)}
  </section></div>;
}

function Orders({ notify }: { notify: Notify }) {
  const [orders, setOrders] = useState<WorkOrder[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [editing, setEditing] = useState<WorkOrder | null>(null);
  const [customerId, setCustomerId] = useState('');
  const [number, setNumber] = useState('');
  const [task, setTask] = useState('');
  const [estimatedPrice, setEstimatedPrice] = useState('');
  const [approved, setApproved] = useState(false);
  const [active, setActive] = useState(true);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [orders, customers] = await Promise.all([
        api<WorkOrder[]>('/api/orders?includeInactive=true'),
        api<Customer[]>('/api/customers?includeInactive=true'),
      ]);
      setOrders(orders);
      setCustomers(customers);
      setError('');
    } catch (error) { setError(message(error)); }
    finally { setLoading(false); }
  }, []);
  useEffect(() => { void load(); }, [load]);
  function reset() {
    setEditing(null); setCustomerId(''); setNumber(''); setTask('');
    setEstimatedPrice(''); setApproved(false); setActive(true);
  }
  function edit(order: WorkOrder) {
    setEditing(order); setCustomerId(order.customerId); setNumber(order.number); setTask(order.task);
    setEstimatedPrice(String(order.estimatedPrice)); setApproved(order.approved); setActive(order.active);
  }
  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true);
    try {
      await api(editing ? `/api/admin/orders/${editing.id}` : '/api/admin/orders',
        editing ? 'PUT' : 'POST', {
          customerId, number, task, estimatedPrice: Number(estimatedPrice.replace(',', '.')),
          approved, active, version: editing?.version,
        });
      reset(); notify('Objednávka byla uložena.'); await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  const customerOptions = customers.filter(customer =>
    customer.active || customer.id === editing?.customerId);
  return <div className="admin-grid"><form className="card" onSubmit={submit}>
    <h2>{editing ? 'Upravit objednávku' : 'Přidat objednávku'}</h2>
    <Field label="Zákazník"><select required value={customerId} onChange={e => setCustomerId(e.target.value)}>
      <option value="">Vyberte zákazníka</option>{customerOptions.map(customer =>
        <option key={customer.id} value={customer.id}>
          {customer.alias} · {customer.name}{!customer.active ? ' (neaktivní)' : ''}
        </option>)}
    </select></Field>
    <Field label="Číslo objednávky"><input required maxLength={100} value={number}
      onChange={e => setNumber(e.target.value)} placeholder="OBJ-2026-001" /></Field>
    <Field label="Úkol"><textarea required rows={3} maxLength={500} value={task}
      onChange={e => setTask(e.target.value)} placeholder="Pojmenování odhadovaného úkolu" /></Field>
    <Field label="Odhadovaná cena (Kč)"><input type="number" min="0.01" max="999999999999.99"
      step="0.01" required value={estimatedPrice} onChange={e => setEstimatedPrice(e.target.value)} /></Field>
    <label className="checkbox"><input type="checkbox" checked={approved}
      onChange={e => setApproved(e.target.checked)} /> Objednávka schválena</label>
    <label className="checkbox"><input type="checkbox" checked={active}
      onChange={e => setActive(e.target.checked)} /> Aktivní pro vykazování</label>
    <p className="muted text-sm">Práci lze zapsat bez objednávky.
      Historické záznamy a jejich vazby zůstávají zachovány.</p>
    <div className="row-actions"><button className="btn" disabled={busy}>Uložit objednávku</button>
      {editing && <button type="button" className="btn-secondary" onClick={reset}>Zrušit úpravu</button>}</div>
  </form><section className="card"><h2>Objednávky a úkoly</h2>
    {error && <p role="alert" className="notice error">{error} <button onClick={() => void load()}>Zkusit znovu</button></p>}
    {loading ? <p role="status">Načítání…</p> : orders.length === 0
      ? <p className="empty">Přidejte první objednávku.</p>
      : orders.map(order => <div className="list-row" key={order.id}>
        <div className="grow"><strong>{order.number} · {order.task}</strong>
          <small>{order.customerAlias} · {order.customerName}</small>
          <small>{order.estimatedPrice.toLocaleString('cs-CZ', { minimumFractionDigits: 2 })} Kč ·
            {order.approved ? ' Schválená' : ' Čeká na schválení'} · {order.active ? 'Aktivní' : 'Neaktivní'}</small>
        </div>
        <button className="btn-secondary" onClick={() => edit(order)}>Upravit</button>
      </div>)}
  </section></div>;
}

function Users({ notify }: { notify: Notify }) {
  const [users, setUsers] = useState<User[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [selectedWorkerId, setSelectedWorkerId] = useState('');
  const [customerIds, setCustomerIds] = useState<string[]>([]);
  const [assignmentBusy, setAssignmentBusy] = useState(false);
  const [assignmentLoading, setAssignmentLoading] = useState(false);
  const [username, setUsername] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [resetUser, setResetUser] = useState<User | null>(null);
  const [resetPassword, setResetPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const load = useCallback(async () => {
    try {
      const [workers, customers] = await Promise.all([
        api<User[]>('/api/admin/users?role=Worker'),
        api<Customer[]>('/api/customers?includeInactive=true'),
      ]);
      setUsers(workers);
      setCustomers(customers);
      setSelectedWorkerId(current => workers.some(worker => worker.id === current) ? current : workers[0]?.id ?? '');
      setError('');
    }
    catch (error) { setError(message(error)); }
  }, []);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => {
    let active = true;
    if (!selectedWorkerId) { setCustomerIds([]); setAssignmentLoading(false); return () => { active = false; }; }
    setAssignmentLoading(true);
    api<string[]>(`/api/admin/workers/${selectedWorkerId}/customers`)
      .then(ids => { if (active) setCustomerIds(ids); })
      .catch(error => { if (active) notify(message(error), true); })
      .finally(() => { if (active) setAssignmentLoading(false); });
    return () => { active = false; };
  }, [selectedWorkerId, notify]);
  async function create(event: FormEvent) {
    event.preventDefault(); setBusy(true);
    try {
      await api('/api/admin/users', 'POST', { username, displayName, password, role: 'Worker' });
      setUsername(''); setDisplayName(''); setPassword(''); notify('Pracovník byl vytvořen.'); await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function toggle(user: User) {
    if (!window.confirm(`${user.active ? 'Deaktivovat' : 'Aktivovat'} účet ${user.displayName}?`)) return;
    setBusy(true);
    try {
      await api(`/api/admin/users/${user.id}/active`, 'PUT', { active: !user.active });
      notify('Stav účtu byl změněn.'); await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function reset(event: FormEvent) {
    event.preventDefault(); if (!resetUser) return; setBusy(true);
    try {
      await api(`/api/admin/users/${resetUser.id}/password`, 'POST', { password: resetPassword });
      setResetUser(null); setResetPassword(''); notify('Heslo bylo změněno a předchozí přihlášení zneplatněna.');
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function saveProjects() {
    if (!selectedWorkerId) return;
    setAssignmentBusy(true);
    try {
      await api(`/api/admin/workers/${selectedWorkerId}/customers`, 'PUT', { customerIds });
      notify('Zákazníci pracovníka byli uloženi.');
    } catch (error) { notify(message(error), true); }
    finally { setAssignmentBusy(false); }
  }
  return <div className="admin-grid"><div><form className="card" onSubmit={create}><h2>Přidat pracovníka</h2>
    <Field label="Jméno pracovníka"><input required maxLength={200} value={displayName} onChange={e => setDisplayName(e.target.value)} autoComplete="off" /></Field>
    <Field label="Uživatelské jméno"><input required minLength={3} maxLength={100} pattern="[a-zA-Z0-9._\-]+" value={username} onChange={e => setUsername(e.target.value)} autoComplete="off" /></Field>
    <Field label="Počáteční heslo (alespoň 12 znaků)"><input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={password} onChange={e => setPassword(e.target.value)} /></Field>
    <button className="btn" disabled={busy}>Vytvořit pracovníka</button>
  </form>{resetUser && <form className="card mt-5" onSubmit={reset}><h2>Nové heslo: {resetUser.displayName}</h2>
    <Field label="Nové heslo"><input type="password" autoComplete="new-password" minLength={12} maxLength={256} required value={resetPassword} onChange={e => setResetPassword(e.target.value)} /></Field>
    <div className="row-actions"><button className="btn" disabled={busy}>Změnit heslo</button><button type="button" className="btn-secondary" onClick={() => { setResetUser(null); setResetPassword(''); }}>Zrušit</button></div>
  </form>}
  <section className="card mt-5"><h2>Přiřazení zákazníků</h2>
    <p className="muted">Pracovník může vykazovat jen zákazníkům, které mu zde přiřadíte.</p>
    <Field label="Pracovník"><select value={selectedWorkerId} onChange={e => setSelectedWorkerId(e.target.value)}>
      {users.map(worker => <option key={worker.id} value={worker.id}>{worker.displayName}{!worker.active ? ' (neaktivní)' : ''}</option>)}
    </select></Field>
    {customers.map(customer => <label className="checkbox" key={customer.id}>
      <input type="checkbox" checked={customerIds.includes(customer.id)} onChange={() => setCustomerIds(current =>
        current.includes(customer.id) ? current.filter(id => id !== customer.id) : [...current, customer.id])} />
      {customer.alias} · {customer.name}{!customer.active ? ' (neaktivní)' : ''}
    </label>)}
    <button className="btn mt-4" disabled={!selectedWorkerId || assignmentBusy || assignmentLoading} onClick={() => void saveProjects()}>Uložit přiřazení</button>
  </section></div><section className="card"><h2>Pracovníci a přístupy</h2>
    <p className="muted">Deaktivace ihned zruší přístup, ale zachová výkazy.</p>
    {error && <p className="notice error" role="alert">{error} <button onClick={() => void load()}>Zkusit znovu</button></p>}
    {users.map(user => <div className="list-row" key={user.id}>
      <div className="grow"><strong>{user.displayName}</strong><small>{user.username} · {user.active ? 'Aktivní' : 'Neaktivní'}</small></div>
      <div className="row-actions"><button disabled={busy} onClick={() => { setResetUser(user); setResetPassword(''); }}>Nové heslo</button>
        <button className={user.active ? 'danger-text' : ''} disabled={busy} onClick={() => void toggle(user)}>{user.active ? 'Deaktivovat' : 'Aktivovat'}</button></div>
    </div>)}
  </section></div>;
}

function Controllers({ notify }: { notify: Notify }) {
  const [controllers, setControllers] = useState<User[]>([]);
  const [workers, setWorkers] = useState<User[]>([]);
  const [assignedWorkers, setAssignedWorkers] = useState<Record<string, string[]>>({});
  const [assignmentsLoading, setAssignmentsLoading] = useState(true);
  const [selectedControllerId, setSelectedControllerId] = useState('');
  const [workerIds, setWorkerIds] = useState<string[]>([]);
  const [assignmentLoading, setAssignmentLoading] = useState(false);
  const [displayName, setDisplayName] = useState('');
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [resetUser, setResetUser] = useState<User | null>(null);
  const [resetPassword, setResetPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const load = useCallback(async () => {
    setAssignmentsLoading(true);
    try {
      const [controllerList, workerList] = await Promise.all([
        api<User[]>('/api/admin/users?role=Controller'),
        api<User[]>('/api/admin/users?role=Worker'),
      ]);
      const assignmentEntries = await Promise.all(controllerList.map(async controller => {
        const ids = await api<string[]>(`/api/admin/controllers/${controller.id}/workers`);
        return [controller.id, workerList.filter(worker => ids.includes(worker.id)).map(worker => worker.displayName)] as const;
      }));
      setControllers(controllerList);
      setWorkers(workerList);
      setAssignedWorkers(Object.fromEntries(assignmentEntries));
      setSelectedControllerId(current => controllerList.some(controller => controller.id === current)
        ? current : controllerList[0]?.id ?? '');
      setError('');
    } catch (error) { setError(message(error)); }
    finally { setAssignmentsLoading(false); }
  }, []);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => {
    let active = true;
    if (!selectedControllerId) { setWorkerIds([]); setAssignmentLoading(false); return () => { active = false; }; }
    setAssignmentLoading(true);
    api<string[]>(`/api/admin/controllers/${selectedControllerId}/workers`)
      .then(ids => { if (active) setWorkerIds(ids); })
      .catch(error => { if (active) notify(message(error), true); })
      .finally(() => { if (active) setAssignmentLoading(false); });
    return () => { active = false; };
  }, [selectedControllerId, notify]);
  async function create(event: FormEvent) {
    event.preventDefault(); setBusy(true);
    try {
      await api('/api/admin/users', 'POST', { username, displayName, password, role: 'Controller' });
      setUsername(''); setDisplayName(''); setPassword('');
      notify('Kontrolor byl vytvořen.');
      await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function saveAssignments() {
    if (!selectedControllerId) return;
    setBusy(true);
    try {
      await api(`/api/admin/controllers/${selectedControllerId}/workers`, 'PUT', { workerIds });
      await load();
      notify('Pracovníci kontrolora byli přiřazeni.');
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function toggle(controller: User) {
    if (!window.confirm(`${controller.active ? 'Deaktivovat' : 'Aktivovat'} účet ${controller.displayName}?`)) return;
    setBusy(true);
    try {
      await api(`/api/admin/users/${controller.id}/active`, 'PUT', { active: !controller.active });
      notify('Stav účtu byl změněn.');
      await load();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  async function reset(event: FormEvent) {
    event.preventDefault(); if (!resetUser) return; setBusy(true);
    try {
      await api(`/api/admin/users/${resetUser.id}/password`, 'POST', { password: resetPassword });
      setResetUser(null); setResetPassword('');
      notify('Heslo kontrolora bylo změněno a předchozí přihlášení zneplatněna.');
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  return <div className="admin-grid"><div><form className="card" onSubmit={create}><h2>Přidat kontrolora</h2>
    <Field label="Jméno kontrolora"><input required maxLength={200} value={displayName} onChange={e => setDisplayName(e.target.value)} autoComplete="off" /></Field>
    <Field label="Uživatelské jméno"><input required minLength={3} maxLength={100} pattern="[a-zA-Z0-9._\-]+" value={username} onChange={e => setUsername(e.target.value)} autoComplete="off" /></Field>
    <Field label="Počáteční heslo (alespoň 12 znaků)"><input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={password} onChange={e => setPassword(e.target.value)} /></Field>
    <button className="btn" disabled={busy}>Vytvořit kontrolora</button>
  </form>
  {resetUser && <form className="card mt-5" onSubmit={reset}><h2>Nové heslo: {resetUser.displayName}</h2>
    <Field label="Nové heslo"><input type="password" autoComplete="new-password" minLength={12} maxLength={256} required value={resetPassword} onChange={e => setResetPassword(e.target.value)} /></Field>
    <div className="row-actions"><button className="btn" disabled={busy}>Změnit heslo</button>
      <button type="button" className="btn-secondary" onClick={() => { setResetUser(null); setResetPassword(''); }}>Zrušit</button></div>
  </form>}
  <section className="card mt-5"><h2>Přiřazení pracovníků</h2>
    <Field label="Kontrolor"><select value={selectedControllerId} onChange={e => setSelectedControllerId(e.target.value)}>
      {controllers.map(controller => <option key={controller.id} value={controller.id}>{controller.displayName}{!controller.active ? ' (neaktivní)' : ''}</option>)}
    </select></Field>
    {workers.map(worker => <label className="checkbox" key={worker.id}>
      <input type="checkbox" checked={workerIds.includes(worker.id)} onChange={() => setWorkerIds(current =>
        current.includes(worker.id) ? current.filter(id => id !== worker.id) : [...current, worker.id])} />
      {worker.displayName}{!worker.active ? ' (neaktivní)' : ''}
    </label>)}
    <button className="btn mt-4" disabled={!selectedControllerId || busy || assignmentLoading} onClick={() => void saveAssignments()}>Uložit přiřazení</button>
  </section></div><section className="card"><h2>Kontroloři a přístupy</h2>
    <p className="muted">Kontrolor uvidí výkazy pouze přiřazených pracovníků.</p>
    {error && <p className="notice error" role="alert">{error} <button onClick={() => void load()}>Zkusit znovu</button></p>}
    {controllers.map(controller => <div className="list-row" key={controller.id}>
      <div className="grow"><strong>{controller.displayName}</strong>
        <small>{controller.username} · {controller.active ? 'Aktivní' : 'Neaktivní'}</small>
        <small>Přiřazení pracovníci: {assignmentsLoading ? 'Načítání…'
          : assignedWorkers[controller.id]?.length ? assignedWorkers[controller.id].join(', ') : 'Bez přiřazených pracovníků'}</small>
      </div>
      <div className="row-actions"><button disabled={busy} onClick={() => { setResetUser(controller); setResetPassword(''); }}>Nové heslo</button>
        <button className={controller.active ? 'danger-text' : ''} disabled={busy} onClick={() => void toggle(controller)}>
          {controller.active ? 'Deaktivovat' : 'Aktivovat'}</button></div>
    </div>)}
  </section></div>;
}

function Account({ user, notify, photoUrl, photoError: initialPhotoError, onPhotoChanged, onChanged }: {
  user: User; notify: Notify; photoUrl: string | null; photoError: string;
  onPhotoChanged: () => void; onChanged: () => void;
}) {
  const [photoBusy, setPhotoBusy] = useState(false);
  const [photoError, setPhotoError] = useState('');
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  async function savePhoto(file: File | undefined) {
    if (!file) return;
    if (!['image/jpeg', 'image/png'].includes(file.type) || file.size === 0 || file.size > 2 * 1024 * 1024) {
      setPhotoError('Vyberte obrázek JPG nebo PNG do 2 MiB.');
      return;
    }
    setPhotoBusy(true);
    setPhotoError('');
    try {
      await uploadProfilePhoto(file);
      onPhotoChanged();
      notify('Profilová fotografie byla uložena.');
    } catch (error) {
      setPhotoError(message(error));
    } finally {
      setPhotoBusy(false);
    }
  }

  async function removePhoto() {
    setPhotoBusy(true);
    setPhotoError('');
    try {
      await deleteProfilePhoto();
      onPhotoChanged();
      notify('Profilová fotografie byla odebrána.');
    } catch (error) {
      setPhotoError(message(error));
    } finally {
      setPhotoBusy(false);
    }
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (newPassword !== confirm) { notify('Nová hesla se neshodují.', true); return; }
    setBusy(true);
    try {
      await api('/api/auth/password', 'POST', { currentPassword, newPassword });
      notify('Heslo bylo změněno. Přihlaste se novým heslem.'); onChanged();
    } catch (error) { notify(message(error), true); }
    finally { setBusy(false); }
  }
  return <div className="account-settings">
    <section className="card account-photo-card"><h2>Profilová fotografie</h2>
      <div className="account-photo-preview">
        {photoUrl
          ? <img src={photoUrl} alt={`Profilová fotografie uživatele ${user.displayName}`} />
          : <span aria-label="Fotografie zatím není nastavena">{user.displayName.slice(0, 1).toLocaleUpperCase('cs-CZ')}</span>}
      </div>
      <p className="muted">Nahrajte fotografii JPG nebo PNG, maximálně 2 MiB.</p>
      <Field label="Vybrat fotografii"><input type="file" accept="image/jpeg,image/png,.jpg,.jpeg,.png"
        disabled={photoBusy} onChange={event => { void savePhoto(event.target.files?.[0]); event.currentTarget.value = ''; }} /></Field>
      {(photoError || initialPhotoError) && <p className="notice error" role="alert">{photoError || initialPhotoError}</p>}
      {photoUrl && <button className="btn-secondary" type="button" disabled={photoBusy} onClick={() => void removePhoto()}>
        {photoBusy ? 'Ukládání…' : 'Odebrat fotografii'}
      </button>}
    </section>
    <form className="card max-w-lg" onSubmit={submit}><h2>Změna hesla</h2><p className="muted">{user.displayName} · {user.username}</p>
    <Field label="Současné heslo"><input type="password" autoComplete="current-password" required maxLength={256} value={currentPassword} onChange={e => setCurrentPassword(e.target.value)} /></Field>
    <Field label="Nové heslo (12–256 znaků)"><input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={newPassword} onChange={e => setNewPassword(e.target.value)} /></Field>
    <Field label="Zopakovat nové heslo"><input type="password" autoComplete="new-password" required minLength={12} maxLength={256} value={confirm} onChange={e => setConfirm(e.target.value)} /></Field>
    <button className="btn" disabled={busy}>Změnit heslo a odhlásit se</button>
    </form>
  </div>;
}
