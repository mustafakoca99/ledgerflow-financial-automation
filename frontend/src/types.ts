export interface UserProfile {
  id: string;
  companyId: string;
  companyName: string;
  baseCurrency: string;
  email: string;
  fullName: string;
  roles: string[];
  isActive: boolean;
  lastLoginAtUtc?: string;
}

export interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  user: UserProfile;
}

export interface InvoiceLine {
  id: string;
  description: string;
  quantity: number;
  unitPrice: number;
  taxRatePercent: number;
  netAmount: number;
  taxAmount: number;
  lineTotal: number;
  expenseAccountCode: string;
}

export interface Invoice {
  id: string;
  invoiceNumber: string;
  vendorName: string;
  vendorTaxId: string;
  vendorIban: string;
  currency: string;
  issueDateUtc: string;
  dueDateUtc: string;
  notes?: string;
  netAmount: number;
  taxAmount: number;
  totalAmount: number;
  status: string;
  isOverdue: boolean;
  createdByUserId: string;
  approvalWorkflowId?: string;
  paymentOrderId?: string;
  accrualJournalEntryId?: string;
  rejectionReason?: string;
  reversalReason?: string;
  createdAtUtc: string;
  submittedAtUtc?: string;
  approvedAtUtc?: string;
  paidAtUtc?: string;
  reversedAtUtc?: string;
  version: number;
  lines: InvoiceLine[];
}

export interface ApprovalStep {
  id: string;
  stepOrder: number;
  requiredRole: string;
  status: string;
  approverUserId?: string;
  approverEmail?: string;
  comment?: string;
  decidedAtUtc?: string;
}

export interface ApprovalWorkflow {
  id: string;
  invoiceId: string;
  invoiceNumber: string;
  vendorName: string;
  amount: number;
  currency: string;
  requestedByUserId: string;
  matchedRuleName: string;
  status: string;
  currentStepOrder: number;
  currentRequiredRole?: string;
  createdAtUtc: string;
  completedAtUtc?: string;
  version: number;
  steps: ApprovalStep[];
}

export interface ApprovalRule {
  id: string;
  name: string;
  minAmount: number;
  maxAmount?: number;
  requiredRoles: string[];
  priority: number;
  isActive: boolean;
}

export interface PaymentOrder {
  id: string;
  paymentReference: string;
  idempotencyKey: string;
  invoiceId: string;
  invoiceNumber: string;
  beneficiaryName: string;
  beneficiaryIban: string;
  amount: number;
  currency: string;
  method: string;
  status: string;
  scheduledDateUtc: string;
  executedAtUtc?: string;
  reversedAtUtc?: string;
  ledgerJournalEntryId?: string;
  reversalJournalEntryId?: string;
  isReconciled: boolean;
  reconciliationMatchId?: string;
  reversalReason?: string;
  createdAtUtc: string;
  version: number;
}

export interface LedgerAccount {
  id: string;
  code: string;
  name: string;
  type: string;
  normalBalance: string;
  currency: string;
  currentBalance: number;
  isActive: boolean;
  version: number;
}

export interface JournalEntryLine {
  id: string;
  accountCode: string;
  accountName: string;
  debit: number;
  credit: number;
  description: string;
}

export interface JournalEntry {
  id: string;
  entryNumber: string;
  referenceNumber: string;
  sourceModule: string;
  sourceEntityId?: string;
  description: string;
  currency: string;
  entryDateUtc: string;
  entryType: string;
  status: string;
  totalDebit: number;
  totalCredit: number;
  reversesEntryId?: string;
  reversedByEntryId?: string;
  reversalReason?: string;
  createdAtUtc: string;
  lines: JournalEntryLine[];
}

export interface TrialBalanceRow {
  accountCode: string;
  accountName: string;
  accountType: string;
  totalDebit: number;
  totalCredit: number;
  netBalance: number;
}

export interface TrialBalance {
  generatedAtUtc: string;
  currency: string;
  grandTotalDebit: number;
  grandTotalCredit: number;
  isBalanced: boolean;
  rows: TrialBalanceRow[];
}

export interface BankTransaction {
  id: string;
  externalTransactionId: string;
  transactionDateUtc: string;
  amount: number;
  currency: string;
  direction: string;
  counterpartyName: string;
  counterpartyIban: string;
  referenceText: string;
  status: string;
  matchedPaymentOrderId?: string;
  matchConfidence?: number;
  matchStrategy?: string;
  discrepancyType?: string;
  discrepancyDetails?: string;
  varianceAmount: number;
}

export interface ReconciliationMatch {
  id: string;
  bankTransactionId: string;
  paymentOrderId: string;
  invoiceId: string;
  paymentReference: string;
  bankAmount: number;
  paymentAmount: number;
  varianceAmount: number;
  confidenceScore: number;
  matchStrategy: string;
  matchedBy: string;
  notes?: string;
  matchedAtUtc: string;
}

export interface UnmatchedPayment {
  paymentOrderId: string;
  paymentReference: string;
  invoiceNumber: string;
  beneficiaryName: string;
  amount: number;
  currency: string;
  executedAtUtc: string;
  daysSinceExecution: number;
}

export interface ReconciliationSummary {
  generatedAtUtc: string;
  totalBankTransactions: number;
  autoMatchedCount: number;
  manualMatchedCount: number;
  discrepancyCount: number;
  unmatchedPaymentsCount: number;
  matchRatePercent: number;
  totalMatchedAmount: number;
  totalDiscrepancyVariance: number;
  bankTransactions: BankTransaction[];
  matches: ReconciliationMatch[];
  unmatchedPayments: UnmatchedPayment[];
}

export interface AuditEntry {
  id: string;
  sequenceNumber: number;
  module: string;
  action: string;
  entityType: string;
  entityId: string;
  actorEmail: string;
  actorRoles: string;
  beforeStateJson?: string;
  afterStateJson?: string;
  metadata?: string;
  correlationId: string;
  ipAddress: string;
  timestampUtc: string;
  previousHash: string;
  entryHash: string;
}

export interface AuditIntegrityResult {
  isIntact: boolean;
  totalChecked: number;
  brokenAtEntryId?: string;
  message: string;
  verifiedAtUtc: string;
}

export interface OutboxMessage {
  id: string;
  eventType: string;
  payload: string;
  correlationId?: string;
  occurredOnUtc: string;
  processedOnUtc?: string;
  status: number;
  retryCount: number;
  lastError?: string;
}

export interface AgingBucket {
  bucket: string;
  invoiceCount: number;
  totalAmount: number;
}

export interface VendorSpend {
  vendorName: string;
  invoiceCount: number;
  totalAmount: number;
}

export interface ExecutiveDashboard {
  generatedAtUtc: string;
  baseCurrency: string;
  totalInvoices: number;
  pendingApprovalCount: number;
  pendingApprovalAmount: number;
  approvedUnpaidCount: number;
  approvedUnpaidAmount: number;
  paidInvoicesCount: number;
  totalPaidAmount: number;
  overdueInvoicesCount: number;
  cashAndBankBalance: number;
  accountsPayableBalance: number;
  totalExpenseBalance: number;
  totalBankTransactions: number;
  matchedBankTransactions: number;
  discrepancyCount: number;
  reconciliationRatePercent: number;
  pendingOutboxCount: number;
  processedOutboxCount: number;
  payablesAging: AgingBucket[];
  spendByVendor: VendorSpend[];
}
