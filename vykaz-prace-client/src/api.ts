export interface User {
  id: string;
  username: string;
  displayName: string;
  role: 'SuperAdmin' | 'Controller' | 'Worker';
  active: boolean;
}

export interface Customer {
  id: string;
  name: string;
  officialName: string | null;
  alias: string;
  active: boolean;
}

export interface WorkOrder {
  id: string;
  customerId: string;
  customerName: string;
  customerAlias: string;
  customerActive: boolean;
  number: string;
  task: string;
  estimatedPrice: number;
  approved: boolean;
  active: boolean;
  version: string;
}

export interface Entry {
  id: string;
  userId: string;
  userName: string;
  customerId: string;
  customerName: string;
  customerAlias: string;
  customerActive: boolean;
  date: string;
  description: string;
  hours: number;
  startTime: string | null;
  endTime: string | null;
  calculatedHours: number | null;
  extraHours: number;
  isNonBillable: boolean;
  version: string;
  workOrderId?: string | null;
  workOrderNumber?: string | null;
  task?: string | null;
  estimatedPrice?: number | null;
}

export interface EntryPage {
  items: Entry[];
  count: number;
  totalHours: number;
  customerSummaries: CustomerSummary[];
  dailyWorkSummaries: DailyWorkSummary[];
  page: number;
  pageSize: number;
}

export interface DailyWorkSummary {
  date: string;
  userId: string;
  userName: string;
  hours: number;
}

export interface CustomerSummary {
  customerId: string;
  alias: string;
  name: string;
  totalHours: number;
  count: number;
}

export interface DataRecoveryCounts {
  customers: number;
  users: number;
  workerCustomerAssignments: number;
  controllerWorkerAssignments: number;
  entries: number;
  orders?: number;
}

export class HttpError extends Error {
  constructor(message: string, public readonly status: number) {
    super(message);
  }
}

async function check(response: Response, path: string): Promise<Response> {
  if (response.ok) return response;
  let message = response.status === 401 ? 'Přihlášení vypršelo. Přihlaste se znovu.'
    : response.status === 403 ? 'K této operaci nemáte oprávnění.'
    : response.status === 429 ? 'Příliš mnoho pokusů. Počkejte minutu a zkuste to znovu.'
    : response.status === 404 ? 'Záznam již neexistuje. Obnovte přehled.'
    : 'Požadavek se nepodařilo zpracovat.';
  if (response.headers.get('content-type')?.includes('json')) {
    const body: { title?: string; requestId?: string } = await response.json();
    if (body.title) message = body.title;
    if (response.status >= 500 && body.requestId) message += ` (ID požadavku: ${body.requestId})`;
  }
  if (response.status === 401 && !path.includes('/auth/login') && !path.includes('/auth/me'))
    window.dispatchEvent(new Event('auth-expired'));
  throw new HttpError(message, response.status);
}

export async function api<T = void>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const headers: Record<string, string> = {};
  if (method !== 'GET') {
    const tokenResponse = await check(await fetch('/api/auth/csrf', { credentials: 'same-origin' }), '/api/auth/csrf');
    const token: { token: string } = await tokenResponse.json();
    headers['X-CSRF-TOKEN'] = token.token;
  }
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  const response = await check(await fetch(path, {
    method, headers, credentials: 'same-origin',
    body: body === undefined ? undefined : JSON.stringify(body),
  }), path);
  return response.status === 204 ? undefined as T : response.json() as Promise<T>;
}

export async function uploadProfilePhoto(file: File): Promise<void> {
  const tokenResponse = await check(await fetch('/api/auth/csrf', { credentials: 'same-origin' }), '/api/auth/csrf');
  const token: { token: string } = await tokenResponse.json();
  const form = new FormData();
  form.append('photo', file);
  const response = await check(await fetch('/api/auth/photo', {
    method: 'PUT',
    headers: { 'X-CSRF-TOKEN': token.token },
    credentials: 'same-origin',
    body: form,
  }), '/api/auth/photo');
  if (response.status !== 204) throw new HttpError('Fotografii se nepodařilo uložit.', response.status);
}

export async function deleteProfilePhoto(): Promise<void> {
  await api('/api/auth/photo', 'DELETE');
}

export async function downloadReport(query: URLSearchParams, format: 'pdf' | 'rtf'): Promise<void> {
  const path = `/api/reports/monthly.${format}?${query}`;
  await downloadDocument(path, `vykaz-prace-${query.get('year')}-${query.get('month')}.${format}`);
}

export async function downloadTaskReport(query: URLSearchParams, format: 'pdf' | 'rtf'): Promise<void> {
  const path = `/api/reports/tasks.${format}?${query}`;
  await downloadDocument(path, `vykaz-ukoly-${query.get('from')}-${query.get('to')}.${format}`);
}

async function downloadDocument(path: string, fallbackName: string): Promise<void> {
  const response = await check(await fetch(path, { credentials: 'same-origin' }), path);
  const url = URL.createObjectURL(await response.blob());
  const disposition = response.headers.get('content-disposition') ?? '';
  const encodedName = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const quotedName = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  const filename = encodedName ? decodeURIComponent(encodedName) : quotedName;
  const link = document.createElement('a');
  link.href = url;
  link.download = filename ?? fallbackName;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export async function downloadDataBundle(): Promise<void> {
  const path = '/api/admin/data/export';
  const response = await check(await fetch(path, { credentials: 'same-origin' }), path);
  const url = URL.createObjectURL(await response.blob());
  const disposition = response.headers.get('content-disposition') ?? '';
  const encodedName = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const quotedName = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  const link = document.createElement('a');
  link.href = url;
  link.download = encodedName ? decodeURIComponent(encodedName) : quotedName ?? 'vykazprace-zaloha.zip';
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export async function validateDataBundle(file: File): Promise<DataRecoveryCounts> {
  const result = await uploadDataBundle('/api/admin/data/import/preview', file);
  return result.counts;
}

export async function restoreDataBundle(file: File, confirmation: string): Promise<DataRecoveryCounts> {
  const result = await uploadDataBundle('/api/admin/data/import', file, confirmation);
  return result.counts;
}

async function uploadDataBundle(path: string, file: File, confirmation?: string): Promise<{ counts: DataRecoveryCounts }> {
  const tokenResponse = await check(await fetch('/api/auth/csrf', { credentials: 'same-origin' }), '/api/auth/csrf');
  const token: { token: string } = await tokenResponse.json();
  const form = new FormData();
  form.append('file', file);
  if (confirmation !== undefined) form.append('confirmation', confirmation);
  const response = await check(await fetch(path, {
    method: 'POST',
    headers: { 'X-CSRF-TOKEN': token.token },
    credentials: 'same-origin',
    body: form,
  }), path);
  return response.json() as Promise<{ counts: DataRecoveryCounts }>;
}
