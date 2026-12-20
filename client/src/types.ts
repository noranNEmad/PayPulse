export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
}

export interface LedgerIntegrityReport {
  isBalanced: boolean;
  totalDebits: number;
  totalCredits: number;
  discrepancy: number;
  transactionCount: number;
  entryCount: number;
}

export interface VolumePoint {
  label: string;
  volume: number;
  fees: number;
  count: number;
}

export interface DashboardStats {
  grossPaymentVolume: number;
  netMerchantVolume: number;
  platformFeeRevenue: number;
  totalTransactions: number;
  succeededCount: number;
  failedCount: number;
  refundedCount: number;
  successRate: number;
  activeMerchants: number;
  ledgerIntegrity: LedgerIntegrityReport;
  volumeSeries: VolumePoint[];
}

export interface Merchant {
  id: string;
  businessName: string;
  email: string;
  apiKey: string;
  defaultCurrency: string;
  platformFeePercentage: number;
  fixedFeeAmount: number;
  availableBalance: number;
  pendingBalance: number;
  isActive: boolean;
  createdAtUtc: string;
}

export interface Payment {
  id: string;
  merchantId: string;
  merchantName: string;
  amount: number;
  currency: string;
  feeAmount: number;
  netAmount: number;
  status: 'Pending' | 'Processing' | 'Succeeded' | 'Failed' | 'Refunded';
  method: string;
  customerEmail: string;
  customerName?: string;
  description?: string;
  idempotencyKey: string;
  externalReference?: string;
  failureReason?: string;
  createdAtUtc: string;
}

export interface Account {
  id: string;
  accountNumber: string;
  name: string;
  currency: string;
  type: 'Asset' | 'Liability' | 'Equity' | 'Revenue' | 'Expense';
  role: string;
  merchantId?: string;
  currentBalance: number;
  isActive: boolean;
}

export interface LedgerEntry {
  id: string;
  accountId: string;
  accountNumber: string;
  accountName: string;
  amount: number;
  currency: string;
  entryType: 'Debit' | 'Credit';
  description: string;
}

export interface LedgerTransaction {
  id: string;
  referenceNumber: string;
  description: string;
  postedAtUtc: string;
  relatedPaymentId?: string;
  totalDebit: number;
  totalCredit: number;
  isBalanced: boolean;
  entries: LedgerEntry[];
}

export interface PaymobConfigStatus {
  isLiveConfigured: boolean;
  mode: string;
  baseUrl: string;
  webhookEndpoint: string;
  supportedCurrencies: string[];
}

export interface PaymobCheckoutResponse {
  payment: Payment;
  intentionId: string;
  clientSecret: string;
  checkoutUrl: string;
  mode: string;
}

export interface PaymobWebhookResult {
  paymentId: string;
  status: string;
  hmacVerified: boolean;
  ledgerPosted: boolean;
  alreadyProcessed: boolean;
  computedHmacPreview: string;
  message: string;
}

export interface RlsTablePolicy {
  tableName: string;
  rlsEnabled: boolean;
  forceRls: boolean;
  appendOnlyImmutable: boolean;
  isolationRule: string;
  enforcementLayers: string;
}

export interface RlsStatus {
  isActive: boolean;
  currentScope: string;
  currentMerchantId?: string;
  currentMerchantName?: string;
  databaseProvider: string;
  sqlScriptPath: string;
  policies: RlsTablePolicy[];
}
