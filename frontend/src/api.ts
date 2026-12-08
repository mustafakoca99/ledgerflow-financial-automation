import type {
  ApprovalRule,
  ApprovalWorkflow,
  AuditEntry,
  AuditIntegrityResult,
  ExecutiveDashboard,
  Invoice,
  JournalEntry,
  LedgerAccount,
  LoginResponse,
  OutboxMessage,
  PaymentOrder,
  ReconciliationSummary,
  TrialBalance,
  UserProfile,
} from './types';

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? '';

let authToken: string | null = localStorage.getItem('ledgerflow_token');

export function setAuthToken(token: string | null) {
  authToken = token;
  if (token) {
    localStorage.setItem('ledgerflow_token', token);
  } else {
    localStorage.removeItem('ledgerflow_token');
  }
}

export function getAuthToken(): string | null {
  return authToken;
}

export class ApiError extends Error {
  status: number;
  errorCode?: string;

  constructor(message: string, status: number, errorCode?: string) {
    super(message);
    this.status = status;
    this.errorCode = errorCode;
  }
}

async function request<T>(
  path: string,
  options: RequestInit = {}
): Promise<{ data: T; headers: Headers }> {
  const headers = new Headers(options.headers);
  if (!headers.has('Content-Type') && options.body) {
    headers.set('Content-Type', 'application/json');
  }
  if (authToken) {
    headers.set('Authorization', `Bearer ${authToken}`);
  }

  const res = await fetch(`${API_BASE}${path}`, { ...options, headers });

  if (!res.ok) {
    let message = `İstek başarısız oldu (${res.status})`;
    let errorCode: string | undefined;
    try {
      const problem = await res.json();
      message = problem.detail || problem.title || message;
      errorCode = problem.errorCode;
    } catch {
      // JSON olmayan hata gövdesi
    }
    throw new ApiError(message, res.status, errorCode);
  }

  const data = (await res.json()) as T;
  return { data, headers: res.headers };
}

export async function downloadPdf(path: string, fallbackFileName: string) {
  const headers = new Headers();
  if (authToken) headers.set('Authorization', `Bearer ${authToken}`);

  const res = await fetch(`${API_BASE}${path}`, { headers });
  if (!res.ok) throw new ApiError('PDF raporu oluşturulamadı', res.status);

  const blob = await res.blob();
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fallbackFileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

export const api = {
  // Kimlik
  login: async (email: string, password: string) =>
    (await request<LoginResponse>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password }),
    })).data,

  me: async () => (await request<UserProfile>('/api/auth/me')).data,
  users: async () => (await request<UserProfile[]>('/api/auth/users')).data,

  // Raporlama
  dashboard: async () => (await request<ExecutiveDashboard>('/api/reports/dashboard')).data,

  // Faturalar
  invoices: async (status?: string, search?: string) => {
    const params = new URLSearchParams();
    if (status) params.set('status', status);
    if (search) params.set('search', search);
    const qs = params.toString() ? `?${params.toString()}` : '';
    return (await request<Invoice[]>(`/api/invoices${qs}`)).data;
  },
  createInvoice: async (payload: unknown) =>
    (await request<Invoice>('/api/invoices', {
      method: 'POST',
      body: JSON.stringify(payload),
    })).data,
  submitInvoice: async (id: string, expectedVersion: number) =>
    (await request<Invoice>(`/api/invoices/${id}/submit`, {
      method: 'POST',
      body: JSON.stringify({ expectedVersion }),
    })).data,
  reverseInvoice: async (id: string, reason: string, expectedVersion: number) =>
    (await request<Invoice>(`/api/invoices/${id}/reverse`, {
      method: 'POST',
      body: JSON.stringify({ reason, expectedVersion }),
    })).data,

  // Onaylar
  workflows: async (status?: string) =>
    (await request<ApprovalWorkflow[]>(`/api/approvals/workflows${status ? `?status=${status}` : ''}`)).data,
  approvalRules: async () => (await request<ApprovalRule[]>('/api/approvals/rules')).data,
  approveWorkflow: async (id: string, comment: string, expectedVersion: number) =>
    (await request<ApprovalWorkflow>(`/api/approvals/workflows/${id}/approve`, {
      method: 'POST',
      body: JSON.stringify({ comment, expectedVersion }),
    })).data,
  rejectWorkflow: async (id: string, reason: string, expectedVersion: number) =>
    (await request<ApprovalWorkflow>(`/api/approvals/workflows/${id}/reject`, {
      method: 'POST',
      body: JSON.stringify({ reason, expectedVersion }),
    })).data,

  // Ödemeler
  payments: async () => (await request<PaymentOrder[]>('/api/payments')).data,
  createPayment: async (payload: unknown, idempotencyKey: string) => {
    const res = await request<PaymentOrder>('/api/payments', {
      method: 'POST',
      headers: { 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(payload),
    });
    return {
      payment: res.data,
      replayed: res.headers.get('X-Idempotency-Replayed') === 'true',
    };
  },
  executePayment: async (id: string, expectedVersion: number) =>
    (await request<PaymentOrder>(`/api/payments/${id}/execute`, {
      method: 'POST',
      body: JSON.stringify({ expectedVersion }),
    })).data,
  reversePayment: async (id: string, reason: string, expectedVersion: number) =>
    (await request<PaymentOrder>(`/api/payments/${id}/reverse`, {
      method: 'POST',
      body: JSON.stringify({ reason, expectedVersion }),
    })).data,

  // Muhasebe (Ledger)
  accounts: async () => (await request<LedgerAccount[]>('/api/ledger/accounts')).data,
  journalEntries: async () => (await request<JournalEntry[]>('/api/ledger/entries?take=100')).data,
  trialBalance: async () => (await request<TrialBalance>('/api/ledger/trial-balance')).data,
  postAdjustment: async (payload: unknown) =>
    (await request<JournalEntry>('/api/ledger/entries/adjustment', {
      method: 'POST',
      body: JSON.stringify(payload),
    })).data,
  reverseJournalEntry: async (id: string, reason: string) =>
    (await request<unknown>(`/api/ledger/entries/${id}/reverse`, {
      method: 'POST',
      body: JSON.stringify({ reason }),
    })).data,

  // Mutabakat
  reconciliationSummary: async () =>
    (await request<ReconciliationSummary>('/api/reconciliation/summary')).data,
  importCsvStatement: async (payload: unknown) =>
    (await request<unknown>('/api/reconciliation/import-csv', {
      method: 'POST',
      body: JSON.stringify(payload),
    })).data,
  runMatching: async () =>
    (await request<ReconciliationSummary>('/api/reconciliation/run-matching', {
      method: 'POST',
    })).data,
  manualMatch: async (payload: unknown) =>
    (await request<unknown>('/api/reconciliation/manual-match', {
      method: 'POST',
      body: JSON.stringify(payload),
    })).data,

  // Denetim ve Sistem
  auditLogs: async (module?: string, search?: string) => {
    const params = new URLSearchParams();
    if (module) params.set('module', module);
    if (search) params.set('search', search);
    const qs = params.toString() ? `?${params.toString()}` : '';
    return (await request<AuditEntry[]>(`/api/audit${qs}`)).data;
  },
  verifyAuditIntegrity: async () =>
    (await request<AuditIntegrityResult>('/api/audit/verify-integrity')).data,
  outboxMessages: async () => (await request<OutboxMessage[]>('/api/system/outbox')).data,
  processOutbox: async () =>
    (await request<{ processedCount: number }>('/api/system/outbox/process', {
      method: 'POST',
    })).data,
};

export function formatMoney(amount: number, currency = 'TRY'): string {
  return (
    new Intl.NumberFormat('tr-TR', {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(amount) + ` ${currency}`
  );
}

export function formatDate(iso?: string): string {
  if (!iso) return '—';
  return new Date(iso).toLocaleDateString('tr-TR', {
    year: 'numeric',
    month: 'short',
    day: '2-digit',
  });
}

export function formatDateTime(iso?: string): string {
  if (!iso) return '—';
  return new Date(iso).toLocaleString('tr-TR', {
    year: 'numeric',
    month: 'short',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
  });
}

const STATUS_TR: Record<string, string> = {
  Draft: 'Taslak',
  Submitted: 'Gönderildi',
  PendingApproval: 'Onay Bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  ScheduledForPayment: 'Ödeme Planlandı',
  Paid: 'Ödendi',
  Reversed: 'Ters Kayıt',
  InProgress: 'Onay Sürecinde',
  Waiting: 'Sırada',
  Pending: 'Bekliyor',
  Cancelled: 'İptal',
  Authorized: 'Yetkilendirildi',
  Processing: 'İşleniyor',
  Executed: 'Gerçekleşti',
  Failed: 'Başarısız',
  Posted: 'İşlendi',
  Standard: 'Standart',
  Reversal: 'Ters Kayıt',
  Adjustment: 'Düzeltme',
  AutoMatched: 'Otomatik Eşleşti',
  ManualMatched: 'Manuel Eşleşti',
  Unmatched: 'Eşleşmedi',
  Discrepancy: 'Uyuşmazlık',
};

const ROLE_TR: Record<string, string> = {
  Admin: 'Yönetici',
  Accountant: 'Muhasebeci',
  Manager: 'Müdür',
  FinanceDirector: 'Finans Direktörü',
  CFO: 'CFO',
  Auditor: 'Denetçi',
};

const ACCOUNT_TYPE_TR: Record<string, string> = {
  Asset: 'Varlık',
  Liability: 'Yükümlülük',
  Equity: 'Özkaynak',
  Revenue: 'Gelir',
  Expense: 'Gider',
};

const STRATEGY_TR: Record<string, string> = {
  ExactReferenceAndAmount: 'Tam Referans ve Tutar',
  InvoiceNumberAndAmount: 'Fatura No ve Tutar',
  IbanAmountAndDateWindow: 'IBAN + Tutar + Tarih',
  ManualMatch: 'Manuel Eşleştirme',
  AmountMismatch: 'Tutar Uyuşmazlığı',
  UnmatchedBankDebit: 'Eşleşmeyen Banka Çıkışı',
};

const AGING_TR: Record<string, string> = {
  'Current (Not Due)': 'Vadesi Gelmemiş',
  '1-30 Days Overdue': '1-30 Gün Gecikmiş',
  '31-60 Days Overdue': '31-60 Gün Gecikmiş',
  '60+ Days Overdue': '60+ Gün Gecikmiş',
};

const MODULE_TR: Record<string, string> = {
  Identity: 'Kimlik',
  Invoices: 'Faturalar',
  Approvals: 'Onaylar',
  Payments: 'Ödemeler',
  Ledger: 'Muhasebe',
  Reconciliation: 'Mutabakat',
  Audit: 'Denetim',
  Reporting: 'Raporlama',
};

const METHOD_TR: Record<string, string> = {
  Eft: 'EFT',
  Fast: 'FAST',
  WireTransfer: 'Havale',
  Swift: 'SWIFT',
};

export const trStatus = (v?: string) => (v ? STATUS_TR[v] ?? v : '—');
export const trRole = (v: string) => ROLE_TR[v] ?? v;
export const trAccountType = (v: string) => ACCOUNT_TYPE_TR[v] ?? v;
export const trStrategy = (v?: string) => (v ? STRATEGY_TR[v] ?? v : '—');
export const trAging = (v: string) => AGING_TR[v] ?? v;
export const trModule = (v: string) => MODULE_TR[v] ?? v;
export const trMethod = (v: string) => METHOD_TR[v] ?? v;
