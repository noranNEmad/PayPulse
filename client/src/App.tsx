import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ArrowDownLeft,
  ArrowUpRight,
  BookOpen,
  Building2,
  Check,
  Copy,
  CreditCard,
  ExternalLink,
  KeyRound,
  Landmark,
  LayoutDashboard,
  Lock,
  Menu,
  Plus,
  RefreshCw,
  RotateCcw,
  ShieldCheck,
  Smartphone,
  Webhook,
  X,
} from 'lucide-react';
import { paypulseApi, setTenantApiKey } from './api';
import {
  CardsGridSkeleton,
  OverviewSkeleton,
  SkeletonBlock,
  TableSectionSkeleton,
} from './components/Skeletons';
import type {
  Account,
  DashboardStats,
  LedgerTransaction,
  Merchant,
  Payment,
  PaymobCheckoutResponse,
  PaymobConfigStatus,
  PaymobWebhookResult,
  RlsStatus,
  VolumePoint,
} from './types';

type Tab = 'overview' | 'payments' | 'paymob' | 'ledger' | 'merchants';

const fmtMoney = (val: number, cur = 'USD') =>
  new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: cur,
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(val);

const genIdemKey = () => {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return `idem_${crypto.randomUUID().replace(/-/g, '').slice(0, 14)}`;
  }
  const bytes = new Uint8Array(7);
  if (typeof crypto !== 'undefined' && typeof crypto.getRandomValues === 'function') {
    crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < bytes.length; i++) bytes[i] = Math.floor(Math.random() * 256);
  }
  return `idem_${Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')}`;
};

const TAB_META: Record<Tab, { title: string; subtitle: string }> = {
  overview: {
    title: 'Overview',
    subtitle: 'Settlement volume, authorization rate, and ledger trial balance',
  },
  payments: {
    title: 'Payments',
    subtitle: 'Process charges, test idempotency replay, and issue contra refunds',
  },
  paymob: {
    title: 'Paymob checkout',
    subtitle: 'Intention API v1 sessions and HMAC-SHA512 webhook verification',
  },
  ledger: {
    title: 'General ledger',
    subtitle: 'Chart of accounts and immutable double-entry journal postings',
  },
  merchants: {
    title: 'Merchants',
    subtitle: 'Onboarded businesses, fee schedules, and settlement balances',
  },
};

export default function App() {
  const [tab, setTab] = useState<Tab>('overview');
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const [stats, setStats] = useState<DashboardStats | null>(null);
  const [merchants, setMerchants] = useState<Merchant[]>([]);
  const [tenantDirectory, setTenantDirectory] = useState<Merchant[]>([]);
  const [activeTenantKey, setActiveTenantKey] = useState<string>('');
  const [rlsStatus, setRlsStatus] = useState<RlsStatus | null>(null);
  const [payments, setPayments] = useState<Payment[]>([]);
  const [paymentsPage, setPaymentsPage] = useState(1);
  const [paymentsTotalCount, setPaymentsTotalCount] = useState(0);
  const [paymentsTotalPages, setPaymentsTotalPages] = useState(1);
  const [paymentsStatusFilter, setPaymentsStatusFilter] = useState('');
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [ledgerTxs, setLedgerTxs] = useState<LedgerTransaction[]>([]);
  const [ledgerPage, setLedgerPage] = useState(1);
  const [ledgerTotalCount, setLedgerTotalCount] = useState(0);
  const [ledgerTotalPages, setLedgerTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [lastSynced, setLastSynced] = useState<string>('');
  const [apiError, setApiError] = useState<string | null>(null);
  const [toast, setToast] = useState<{ type: 'success' | 'info' | 'error'; title: string; detail?: string } | null>(null);
  const [copiedKey, setCopiedKey] = useState<string | null>(null);

  // Payment simulator form
  const [selectedMerchantId, setSelectedMerchantId] = useState('');
  const [amount, setAmount] = useState('250.00');
  const [customerEmail, setCustomerEmail] = useState('alex.rivera@fintech.dev');
  const [customerName, setCustomerName] = useState('Alex Rivera');
  const [description, setDescription] = useState('Enterprise invoice #4102');
  const [method, setMethod] = useState('StripeCheckout');
  const [idempotencyKey, setIdempotencyKey] = useState(genIdemKey);
  const [submittingPayment, setSubmittingPayment] = useState(false);

  // Merchant creation form
  const [newBizName, setNewBizName] = useState('');
  const [newBizEmail, setNewBizEmail] = useState('');
  const [creatingMerchant, setCreatingMerchant] = useState(false);

  // Paymob checkout & webhook state
  const [paymobConfig, setPaymobConfig] = useState<PaymobConfigStatus | null>(null);
  const [pmAmount, setPmAmount] = useState('1500.00');
  const [pmCurrency, setPmCurrency] = useState('EGP');
  const [pmFirstName, setPmFirstName] = useState('Salma');
  const [pmLastName, setPmLastName] = useState('Hassan');
  const [pmEmail, setPmEmail] = useState('salma.hassan@cairo.eg');
  const [pmPhone, setPmPhone] = useState('+201012345678');
  const [pmDesc, setPmDesc] = useState('Order #EG-9042');
  const [pmWallet, setPmWallet] = useState(false);
  const [pmLoading, setPmLoading] = useState(false);
  const [lastPaymobCheckout, setLastPaymobCheckout] = useState<PaymobCheckoutResponse | null>(null);
  const [lastWebhookResult, setLastWebhookResult] = useState<PaymobWebhookResult | null>(null);

  const showToast = (type: 'success' | 'info' | 'error', title: string, detail?: string) => {
    setToast({ type, title, detail });
    setTimeout(() => setToast(null), 5000);
  };

  const refreshAll = useCallback(async () => {
    try {
      setLoading(true);
      setApiError(null);
      const [s, m, pPage, a, lPage, pmCfg, rls] = await Promise.all([
        paypulseApi.getStats(),
        paypulseApi.getMerchants(),
        paypulseApi.getPayments(paymentsPage, 8, paymentsStatusFilter || undefined),
        paypulseApi.getAccounts(),
        paypulseApi.getLedgerTransactions(ledgerPage, 6),
        paypulseApi.getPaymobConfig(),
        paypulseApi.getRlsStatus(),
      ]);
      setStats(s);
      setMerchants(m);
      setPayments(pPage.items);
      setPaymentsTotalCount(pPage.totalCount);
      setPaymentsTotalPages(pPage.totalPages);
      setAccounts(a);
      setLedgerTxs(lPage.items);
      setLedgerTotalCount(lPage.totalCount);
      setLedgerTotalPages(lPage.totalPages);
      setPaymobConfig(pmCfg);
      setRlsStatus(rls);
      if (rls.currentScope === 'PlatformAdmin' && m.length > 0) {
        setTenantDirectory(m);
      }
      setLastSynced(new Date().toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit', second: '2-digit' }));
      if (m.length > 0 && (!selectedMerchantId || !m.some((x) => x.id === selectedMerchantId))) {
        setSelectedMerchantId(m[0].id);
      }
    } catch (e) {
      setApiError(e instanceof Error ? e.message : 'Unable to reach PayPulse API on port 5003');
    } finally {
      setLoading(false);
    }
  }, [selectedMerchantId, paymentsPage, paymentsStatusFilter, ledgerPage]);

  useEffect(() => {
    refreshAll();
  }, [refreshAll]);

  const handleProcessPayment = async () => {
    if (!selectedMerchantId) return;
    setSubmittingPayment(true);
    try {
      const keyToUse = idempotencyKey.trim() || genIdemKey();
      const { payment, replayed } = await paypulseApi.processPayment(
        {
          merchantId: selectedMerchantId,
          amount: parseFloat(amount),
          currency: 'USD',
          customerEmail,
          customerName,
          description,
          method,
        },
        keyToUse
      );

      if (replayed) {
        showToast(
          'info',
          'Idempotency key replayed',
          `X-Idempotency-Replayed: true · Returned original payment ${payment.id.slice(0, 8)} without re-charging`
        );
      } else if (payment.status === 'Succeeded') {
        showToast(
          'success',
          `Settled ${fmtMoney(payment.amount, payment.currency)}`,
          `Merchant net ${fmtMoney(payment.netAmount, payment.currency)} · Platform fee ${fmtMoney(payment.feeAmount, payment.currency)}`
        );
      } else {
        showToast('error', 'Payment declined', payment.failureReason || 'Declined by issuing bank');
      }
      await refreshAll();
    } catch (e) {
      showToast('error', 'Payment failed', e instanceof Error ? e.message : 'Request rejected');
    } finally {
      setSubmittingPayment(false);
    }
  };

  const handleRefund = async (paymentId: string) => {
    try {
      const refunded = await paypulseApi.refundPayment(paymentId);
      showToast(
        'success',
        `Refunded ${fmtMoney(refunded.amount, refunded.currency)}`,
        'Contra double-entry reversal posted to general ledger'
      );
      await refreshAll();
    } catch (e) {
      showToast('error', 'Refund failed', e instanceof Error ? e.message : 'Could not reverse payment');
    }
  };

  const handleCreateMerchant = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newBizName.trim() || !newBizEmail.trim()) return;
    setCreatingMerchant(true);
    try {
      const created = await paypulseApi.createMerchant({
        businessName: newBizName.trim(),
        email: newBizEmail.trim(),
        defaultCurrency: 'USD',
      });
      setNewBizName('');
      setNewBizEmail('');
      showToast(
        'success',
        `Merchant created: ${created.businessName}`,
        'Provisioned available and pending settlement ledger accounts'
      );
      await refreshAll();
    } catch (err) {
      showToast('error', 'Onboarding failed', err instanceof Error ? err.message : 'Unable to create merchant');
    } finally {
      setCreatingMerchant(false);
    }
  };

  const handleInitiatePaymob = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedMerchantId) return;
    setPmLoading(true);
    try {
      const result = await paypulseApi.initiatePaymobCheckout(
        {
          merchantId: selectedMerchantId,
          amount: parseFloat(pmAmount),
          currency: pmCurrency,
          customerEmail: pmEmail,
          firstName: pmFirstName,
          lastName: pmLastName,
          phoneNumber: pmPhone,
          description: pmDesc,
          useMobileWallet: pmWallet,
        },
        `pm_${genIdemKey()}`
      );
      setLastPaymobCheckout(result);
      showToast(
        'info',
        `Paymob intention created (${result.intentionId})`,
        'Status is Pending until a signed HMAC-SHA512 webhook confirms settlement'
      );
      await refreshAll();
    } catch (err) {
      showToast('error', 'Paymob intention failed', err instanceof Error ? err.message : 'Request failed');
    } finally {
      setPmLoading(false);
    }
  };

  const handleSimulatePaymobWebhook = async (paymentId: string, succeed: boolean) => {
    try {
      const res = await paypulseApi.simulatePaymobWebhook(paymentId, succeed);
      setLastWebhookResult(res);
      showToast(
        succeed ? 'success' : 'error',
        succeed ? 'Webhook verified and settled' : 'Declined webhook verified',
        res.message
      );
      await refreshAll();
    } catch (err) {
      showToast('error', 'Webhook rejected', err instanceof Error ? err.message : 'Invalid HMAC signature');
    }
  };

  const copyText = (text: string) => {
    navigator.clipboard.writeText(text);
    setCopiedKey(text);
    setTimeout(() => setCopiedKey(null), 1600);
  };

  const paymobPayments = useMemo(
    () => payments.filter((p) => p.method === 'PaymobCard' || p.method === 'PaymobWallet'),
    [payments]
  );

  const navPrimary: { id: Tab; label: string; icon: typeof LayoutDashboard }[] = [
    { id: 'overview', label: 'Overview', icon: LayoutDashboard },
    { id: 'payments', label: 'Payments', icon: CreditCard },
    { id: 'paymob', label: 'Paymob checkout', icon: Landmark },
  ];

  const navAccounting: { id: Tab; label: string; icon: typeof LayoutDashboard }[] = [
    { id: 'ledger', label: 'General ledger', icon: BookOpen },
    { id: 'merchants', label: 'Merchants', icon: Building2 },
  ];

  const handleSwitchTenantScope = async (apiKey: string) => {
    setActiveTenantKey(apiKey);
    setTenantApiKey(apiKey || null);
    setPaymentsPage(1);
    setLedgerPage(1);
    await refreshAll();
    const target = tenantDirectory.find((m) => m.apiKey === apiKey);
    showToast(
      'info',
      target ? `RLS tenant scope: ${target.businessName}` : 'RLS scope: Platform admin',
      target
        ? 'X-Merchant-Api-Key active · All queries filtered to this merchant only'
        : 'Viewing all merchants and global clearing accounts'
    );
  };

  const selectTab = (next: Tab) => {
    setTab(next);
    setMobileMenuOpen(false);
  };

  const sidebarContent = (
    <div className="flex flex-col justify-between h-full">
      <div>
        {/* Flat Swiss wordmark & geometric ledger mark */}
        <div className="flex items-center gap-2.5 px-2 h-10 mb-6">
          <div className="w-6 h-6 rounded-[6px] bg-[#171717] flex items-center justify-center shrink-0">
            <svg width="14" height="14" viewBox="0 0 14 14" fill="none" aria-hidden="true">
              <rect x="2" y="3" width="10" height="2" rx="0.5" fill="#FFFFFF" />
              <rect x="2" y="6.5" width="7" height="2" rx="0.5" fill="#FFFFFF" />
              <rect x="2" y="10" width="10" height="1.5" rx="0.5" fill="#0E7C5B" />
            </svg>
          </div>
          <span className="text-[16px] font-semibold leading-none text-[#171717]">PayPulse</span>
          <span className="ml-auto font-mono text-[11px] text-[#737373]">v1.0</span>
        </div>

        {/* Navigation group 1: Operations */}
        <div className="px-2 mb-2 text-[12px] font-medium text-[#737373]">Operations</div>
        <nav className="space-y-1">
          {navPrimary.map((item) => (
            <NavRow
              key={item.id}
              active={tab === item.id}
              label={item.label}
              icon={item.icon}
              onClick={() => selectTab(item.id)}
            />
          ))}
        </nav>

        {/* Navigation group 2: Accounting (24px above, 8px below) */}
        <div className="px-2 mt-6 mb-2 text-[12px] font-medium text-[#737373]">Accounting</div>
        <nav className="space-y-1">
          {navAccounting.map((item) => (
            <NavRow
              key={item.id}
              active={tab === item.id}
              label={item.label}
              icon={item.icon}
              onClick={() => selectTab(item.id)}
            />
          ))}
        </nav>
      </div>

      {/* Signature Detail: Trial Balance Verification Stamp */}
      <div className="space-y-3 pt-4 border-t border-neutral-900/8">
        <div className="rounded-[10px] bg-white border border-neutral-900/8 p-3 shadow-[0_1px_2px_rgba(0,0,0,0.04)]">
          <div className="flex items-center justify-between mb-1.5">
            <span className="text-[12px] font-medium text-[#525252]">Trial balance</span>
            {loading && !stats ? (
              <SkeletonBlock className="h-3.5 w-14" />
            ) : (
              <span className="inline-flex items-center gap-1.5 text-[12px] font-medium text-[#0B6349]">
                <span className="w-1.5 h-1.5 rounded-full bg-[#0E7C5B]" />
                {stats?.ledgerIntegrity.isBalanced ? 'Balanced' : 'Pending'}
              </span>
            )}
          </div>
          {loading && !stats ? (
            <div className="space-y-1.5 mt-1">
              <SkeletonBlock className="h-3.5 w-32" />
              <SkeletonBlock className="h-3 w-24" />
            </div>
          ) : (
            <>
              <div className="font-mono text-[12px] tabular-nums text-[#171717]">
                DR = CR · {stats ? fmtMoney(stats.ledgerIntegrity.totalDebits) : '$0.00'}
              </div>
              <div className="font-mono text-[11px] tabular-nums text-[#737373] mt-0.5">
                {stats ? `${stats.ledgerIntegrity.discrepancy.toFixed(2)} discrepancy` : 'Checking ledger'}
              </div>
            </>
          )}
        </div>

        <div className="flex items-center justify-between px-2 text-[12px] text-[#737373]">
          <span className="inline-flex items-center gap-2">
            <span className={`w-1.5 h-1.5 rounded-full ${apiError ? 'bg-[#DC2626]' : 'bg-[#15803D]'}`} />
            <span>.NET 10 engine</span>
          </span>
          <span className="font-mono">:5003</span>
        </div>
      </div>
    </div>
  );

  return (
    <div className="min-h-screen flex bg-[#FAFAFA] text-[#171717]">
      {/* Desktop Sidebar (240px) */}
      <aside className="hidden md:flex w-60 shrink-0 flex-col bg-[#F4F4F5] border-r border-neutral-900/8 p-4">
        {sidebarContent}
      </aside>

      {/* Mobile Drawer */}
      {mobileMenuOpen && (
        <div className="fixed inset-0 z-50 md:hidden flex">
          <div className="w-64 bg-[#F4F4F5] border-r border-neutral-900/10 p-4 shadow-[0_8px_24px_rgba(0,0,0,0.12)]">
            <div className="flex justify-end mb-2">
              <button
                onClick={() => setMobileMenuOpen(false)}
                className="p-1.5 rounded-[8px] text-[#525252] hover:bg-neutral-900/5"
                aria-label="Close navigation"
              >
                <X className="w-4 h-4" strokeWidth={1.5} />
              </button>
            </div>
            {sidebarContent}
          </div>
          <div className="flex-1 bg-neutral-900/20" onClick={() => setMobileMenuOpen(false)} />
        </div>
      )}

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col min-w-0">
        {/* Top Bar (56px height) */}
        <header className="h-14 border-b border-neutral-900/8 bg-[#FAFAFA] px-6 lg:px-8 flex items-center justify-between gap-4 shrink-0">
          <div className="flex items-center gap-3 min-w-0">
            <button
              onClick={() => setMobileMenuOpen(true)}
              className="md:hidden p-1.5 rounded-[8px] border border-neutral-900/10 bg-white text-[#525252]"
              aria-label="Open navigation"
            >
              <Menu className="w-4 h-4" strokeWidth={1.5} />
            </button>
            <div className="flex items-baseline gap-3 min-w-0">
              <h1 className="text-[18px] font-medium text-[#171717] truncate">{TAB_META[tab].title}</h1>
              <span className="hidden lg:inline text-[13px] text-[#737373] truncate">{TAB_META[tab].subtitle}</span>
            </div>
          </div>

          <div className="flex items-center gap-3 shrink-0">
            {/* Live RLS Tenant Scope Switcher */}
            <div className="hidden md:flex items-center gap-1.5 h-8 px-2.5 rounded-[8px] bg-white border border-neutral-900/12">
              <Lock className="w-3.5 h-3.5 text-[#0E7C5B] shrink-0" strokeWidth={1.5} />
              <select
                aria-label="RLS tenant scope"
                value={activeTenantKey}
                onChange={(e) => handleSwitchTenantScope(e.target.value)}
                className="bg-transparent text-[12px] font-medium text-[#171717] focus:outline-none cursor-pointer pr-1"
              >
                <option value="">RLS: Platform admin (All)</option>
                {tenantDirectory.map((m) => (
                  <option key={m.id} value={m.apiKey}>
                    RLS Tenant: {m.businessName}
                  </option>
                ))}
              </select>
            </div>
            {lastSynced && (
              <span className="hidden xl:inline font-mono text-[12px] tabular-nums text-[#737373]">
                Synced {lastSynced}
              </span>
            )}
            <a
              href="/scalar/v1"
              target="_blank"
              rel="noreferrer"
              className="text-[13px] font-medium text-[#525252] hover:text-[#171717] transition-colors duration-150"
            >
              API reference
            </a>
            <button
              onClick={() => refreshAll()}
              className="inline-flex items-center gap-2 h-8 px-3 rounded-[8px] bg-white border border-neutral-900/12 hover:bg-[#F4F4F5] active:scale-[0.98] text-[13px] font-medium text-[#171717] transition-[background-color,transform] duration-150 cursor-pointer shadow-[0_1px_2px_rgba(0,0,0,0.04)]"
            >
              <RefreshCw className={`w-3.5 h-3.5 text-[#525252] ${loading ? 'animate-spin' : ''}`} strokeWidth={1.5} />
              <span>Sync</span>
            </button>
          </div>
        </header>

        {/* Scrollable Canvas */}
        <main className="flex-1 overflow-y-auto px-6 lg:px-8 py-6">
          <div className="max-w-[1440px] mx-auto space-y-6">
            {/* Inline Notification Banner */}
            {toast && (
              <div
                className={`rounded-[10px] border px-4 py-3 flex items-start justify-between gap-4 bg-white shadow-[0_1px_2px_rgba(0,0,0,0.05)] ${
                  toast.type === 'success'
                    ? 'border-[#15803D]/25'
                    : toast.type === 'error'
                      ? 'border-[#DC2626]/25'
                      : 'border-neutral-900/12'
                }`}
              >
                <div className="flex items-start gap-2.5">
                  <span
                    className={`mt-1.5 w-2 h-2 rounded-full shrink-0 ${
                      toast.type === 'success'
                        ? 'bg-[#15803D]'
                        : toast.type === 'error'
                          ? 'bg-[#DC2626]'
                          : 'bg-[#0E7C5B]'
                    }`}
                  />
                  <div>
                    <p className="text-[14px] font-medium text-[#171717]">{toast.title}</p>
                    {toast.detail && <p className="text-[12px] font-mono text-[#525252] mt-0.5">{toast.detail}</p>}
                  </div>
                </div>
                <button
                  onClick={() => setToast(null)}
                  className="text-[#737373] hover:text-[#171717] p-0.5 cursor-pointer"
                  aria-label="Dismiss"
                >
                  <X className="w-4 h-4" strokeWidth={1.5} />
                </button>
              </div>
            )}

            {apiError && (
              <div className="rounded-[10px] border border-[#DC2626]/25 bg-white px-4 py-3 text-[13px] text-[#525252]">
                <span className="font-medium text-[#DC2626]">Backend unreachable:</span> {apiError}. Run{' '}
                <code className="px-1.5 py-0.5 rounded-[5px] bg-[#F4F4F5] border border-neutral-900/8 font-mono text-[12px] text-[#171717]">
                  dotnet run --project src/PayPulse.API
                </code>
              </div>
            )}

            {/* ==================== OVERVIEW TAB ==================== */}
            {tab === 'overview' && loading && !stats && <OverviewSkeleton />}

            {tab === 'overview' && stats && (
              <div key="overview" className="space-y-6 animate-swiss-enter">
                {/* Unified 4-Column Stat Strip (Numbers only, quiet hairlines) */}
                <section className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 divide-y sm:divide-y-0 sm:divide-x divide-neutral-900/8">
                  <StatCell
                    label="Gross payment volume"
                    value={fmtMoney(stats.grossPaymentVolume)}
                    meta={`${stats.succeededCount} settled of ${stats.totalTransactions} attempts`}
                    highlight
                  />
                  <StatCell
                    label="Net merchant settlements"
                    value={fmtMoney(stats.netMerchantVolume)}
                    meta={`Across ${stats.activeMerchants} active merchants`}
                  />
                  <StatCell
                    label="Platform fee revenue"
                    value={fmtMoney(stats.platformFeeRevenue)}
                    meta="2.5% + $0.30 standard rate"
                  />
                  <StatCell
                    label="Authorization rate"
                    value={`${stats.successRate.toFixed(1)}%`}
                    meta={`${stats.failedCount} declined · ${stats.refundedCount} refunded`}
                  />
                </section>

                {/* Asymmetric 8 / 4 Split: Primary Chart + Verification & Recent Feed */}
                <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
                  <div className="lg:col-span-8 rounded-[12px] bg-white border border-neutral-900/8 p-6 shadow-[0_1px_2px_rgba(0,0,0,0.04)] flex flex-col justify-between">
                    <div className="flex flex-wrap items-baseline justify-between gap-2 mb-6">
                      <div>
                        <h2 className="text-[15px] font-medium text-[#171717]">7-day settlement volume</h2>
                        <p className="text-[13px] text-[#737373] mt-0.5">
                          Daily settled gross volume across cleared journal entries
                        </p>
                      </div>
                      <span className="font-mono text-[12px] text-[#737373]">USD · Settled</span>
                    </div>

                    <SettlementVolumeChart series={stats.volumeSeries} />
                  </div>

                  <div className="lg:col-span-4 space-y-6">
                    {/* Ledger Trial Balance Summary */}
                    <div className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)]">
                      <div className="flex items-center justify-between mb-4">
                        <h2 className="text-[14px] font-medium text-[#171717]">Double-entry integrity</h2>
                        <span className="inline-flex items-center gap-1.5 text-[12px] font-medium text-[#0B6349]">
                          <ShieldCheck className="w-4 h-4 text-[#0E7C5B]" strokeWidth={1.5} />
                          Verified
                        </span>
                      </div>

                      <div className="space-y-2.5 font-mono text-[13px] tabular-nums">
                        <div className="flex items-center justify-between py-1.5 border-b border-neutral-900/6">
                          <span className="font-sans text-[#525252]">Total debits</span>
                          <span className="font-medium text-[#171717]">{fmtMoney(stats.ledgerIntegrity.totalDebits)}</span>
                        </div>
                        <div className="flex items-center justify-between py-1.5 border-b border-neutral-900/6">
                          <span className="font-sans text-[#525252]">Total credits</span>
                          <span className="font-medium text-[#171717]">{fmtMoney(stats.ledgerIntegrity.totalCredits)}</span>
                        </div>
                        <div className="flex items-center justify-between py-1.5">
                          <span className="font-sans text-[#525252]">Discrepancy</span>
                          <span className="font-medium text-[#0B6349]">
                            {fmtMoney(stats.ledgerIntegrity.discrepancy)}
                          </span>
                        </div>
                      </div>

                      <div className="mt-4 pt-3 border-t border-neutral-900/8 flex items-center justify-between text-[12px] text-[#737373]">
                        <span>{stats.ledgerIntegrity.transactionCount} journal entries</span>
                        <span>{stats.ledgerIntegrity.entryCount} ledger lines</span>
                      </div>
                    </div>

                    {/* Recent Settlements List */}
                    <div className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)]">
                      <div className="flex items-center justify-between mb-3">
                        <h2 className="text-[14px] font-medium text-[#171717]">Recent settlements</h2>
                        <button
                          onClick={() => setTab('payments')}
                          className="text-[12px] font-medium text-[#0B6349] hover:text-[#171717] transition-colors duration-150 cursor-pointer"
                        >
                          All payments
                        </button>
                      </div>
                      <div className="divide-y divide-neutral-900/6">
                        {payments.slice(0, 5).map((p) => (
                          <div key={p.id} className="py-2.5 flex items-center justify-between gap-3">
                            <div className="min-w-0">
                              <p className="text-[13px] font-medium text-[#171717] truncate">
                                {p.customerName || p.customerEmail}
                              </p>
                              <p className="text-[12px] text-[#737373] truncate">{p.merchantName}</p>
                            </div>
                            <div className="text-right shrink-0">
                              <p className="font-mono text-[13px] font-medium tabular-nums text-[#171717]">
                                {fmtMoney(p.amount, p.currency)}
                              </p>
                              <StatusTag status={p.status} />
                            </div>
                          </div>
                        ))}
                      </div>
                    </div>
                  </div>
                </div>
              </div>
            )}

            {/* ==================== PAYMENTS TAB ==================== */}
            {tab === 'payments' && (
              <div key="payments" className="grid grid-cols-1 lg:grid-cols-12 gap-6 animate-swiss-enter">
                {/* Left Form (4 cols) */}
                <div className="lg:col-span-4 rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-4 h-fit">
                  <div className="flex items-center justify-between">
                    <h2 className="text-[15px] font-medium text-[#171717]">Create charge</h2>
                    <button
                      type="button"
                      onClick={() => {
                        setCustomerEmail('decline.test@card.io');
                        setIdempotencyKey(genIdemKey());
                      }}
                      className="text-[12px] font-medium text-[#737373] hover:text-[#DC2626] transition-colors duration-150 cursor-pointer"
                    >
                      Use declined card
                    </button>
                  </div>

                  <div className="space-y-3 text-[13px]">
                    <Field label="Merchant">
                      <select
                        value={selectedMerchantId}
                        onChange={(e) => setSelectedMerchantId(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      >
                        {merchants.map((m) => (
                          <option key={m.id} value={m.id}>
                            {m.businessName} ({fmtMoney(m.availableBalance, m.defaultCurrency)})
                          </option>
                        ))}
                      </select>
                    </Field>

                    <div className="grid grid-cols-2 gap-3">
                      <Field label="Amount (USD)">
                        <input
                          type="number"
                          step="0.01"
                          value={amount}
                          onChange={(e) => setAmount(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 font-mono tabular-nums text-[#171717]"
                        />
                      </Field>
                      <Field label="Method">
                        <select
                          value={method}
                          onChange={(e) => setMethod(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                        >
                          <option value="StripeCheckout">Stripe Checkout</option>
                          <option value="CreditCard">Credit card</option>
                          <option value="DigitalWallet">Digital wallet</option>
                          <option value="BankTransfer">Bank transfer</option>
                        </select>
                      </Field>
                    </div>

                    <Field label="Customer email">
                      <input
                        type="email"
                        value={customerEmail}
                        onChange={(e) => setCustomerEmail(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      />
                    </Field>

                    <Field label="Customer name">
                      <input
                        type="text"
                        value={customerName}
                        onChange={(e) => setCustomerName(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      />
                    </Field>

                    <Field label="Description">
                      <input
                        type="text"
                        value={description}
                        onChange={(e) => setDescription(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      />
                    </Field>

                    <div className="pt-1">
                      <div className="flex items-center justify-between mb-1.5">
                        <label className="text-[12px] font-medium text-[#525252] inline-flex items-center gap-1.5">
                          <KeyRound className="w-3.5 h-3.5 text-[#737373]" strokeWidth={1.5} />
                          <span>Idempotency-Key header</span>
                        </label>
                        <button
                          type="button"
                          onClick={() => setIdempotencyKey(genIdemKey())}
                          className="text-[12px] font-medium text-[#0B6349] hover:text-[#171717] transition-colors duration-150 cursor-pointer"
                        >
                          New key
                        </button>
                      </div>
                      <input
                        type="text"
                        value={idempotencyKey}
                        onChange={(e) => setIdempotencyKey(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-[#F4F4F5] border border-neutral-900/12 px-3 font-mono text-[12px] text-[#171717]"
                      />
                    </div>

                    <div className="pt-2 space-y-2">
                      <button
                        disabled={submittingPayment}
                        onClick={handleProcessPayment}
                        className="w-full h-9 rounded-[8px] bg-[#171717] hover:bg-[#2E2E2E] active:scale-[0.98] disabled:opacity-50 font-medium text-white text-[13px] transition-[background-color,transform] duration-150 cursor-pointer"
                      >
                        {submittingPayment ? 'Processing...' : `Charge ${fmtMoney(parseFloat(amount) || 0)}`}
                      </button>
                      <button
                        disabled={submittingPayment}
                        onClick={handleProcessPayment}
                        className="w-full h-9 rounded-[8px] bg-[#F4F4F5] hover:bg-neutral-900/10 border border-neutral-900/10 active:scale-[0.98] text-[#171717] font-medium text-[13px] transition-[background-color,transform] duration-150 cursor-pointer"
                      >
                        Replay same key
                      </button>
                    </div>
                  </div>
                </div>

                {/* Right Table (8 cols) */}
                <div className="lg:col-span-8">
                  {loading && payments.length === 0 ? (
                    <TableSectionSkeleton rows={6} />
                  ) : (
                    <div className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden">
                      <div className="px-5 py-4 border-b border-neutral-900/8 flex flex-wrap items-center justify-between gap-3">
                        <div className="flex items-center gap-3">
                          <h2 className="text-[15px] font-medium text-[#171717]">Transactions</h2>
                          <span className="font-mono text-[12px] tabular-nums text-[#737373]">
                            {paymentsTotalCount} total
                          </span>
                        </div>
                        <select
                          aria-label="Filter payments by status"
                          value={paymentsStatusFilter}
                          onChange={(e) => {
                            setPaymentsStatusFilter(e.target.value);
                            setPaymentsPage(1);
                          }}
                          className="h-8 rounded-[8px] bg-[#FAFAFA] border border-neutral-900/12 px-2.5 text-[12px] text-[#171717]"
                        >
                          <option value="">All statuses</option>
                          <option value="Succeeded">Succeeded</option>
                          <option value="Pending">Pending</option>
                          <option value="Failed">Failed</option>
                          <option value="Refunded">Refunded</option>
                        </select>
                      </div>
                  <div className="overflow-x-auto">
                    <table className="w-full text-left text-[13px]">
                      <thead className="bg-[#FAFAFA] text-[12px] font-medium text-[#737373] border-b border-neutral-900/8">
                        <tr>
                          <th className="px-5 py-3 font-medium">Customer</th>
                          <th className="px-4 py-3 font-medium text-right">Amount</th>
                          <th className="px-4 py-3 font-medium text-right">Fee / Net</th>
                          <th className="px-4 py-3 font-medium">Status</th>
                          <th className="px-4 py-3 font-medium">Idempotency key</th>
                          <th className="px-5 py-3 font-medium text-right">Action</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-neutral-900/6">
                        {payments.map((p) => (
                          <tr key={p.id} className="hover:bg-[#F4F4F5]/60 transition-colors duration-150">
                            <td className="px-5 py-3">
                              <p className="font-medium text-[#171717]">{p.customerName || p.customerEmail}</p>
                              <p className="text-[12px] text-[#737373]">
                                {p.merchantName} · {p.method}
                              </p>
                            </td>
                            <td className="px-4 py-3 text-right font-mono font-medium tabular-nums text-[#171717]">
                              {fmtMoney(p.amount, p.currency)}
                            </td>
                            <td className="px-4 py-3 text-right font-mono text-[12px] tabular-nums">
                              <div className="text-[#737373]">{fmtMoney(p.feeAmount, p.currency)}</div>
                              <div className="text-[#171717]">{fmtMoney(p.netAmount, p.currency)}</div>
                            </td>
                            <td className="px-4 py-3">
                              <StatusTag status={p.status} />
                            </td>
                            <td className="px-4 py-3">
                              <code className="inline-block text-[11px] px-2 py-0.5 rounded-[5px] bg-[#F4F4F5] border border-neutral-900/8 text-[#525252] font-mono">
                                {p.idempotencyKey}
                              </code>
                            </td>
                            <td className="px-5 py-3 text-right">
                              {p.status === 'Succeeded' ? (
                                <button
                                  onClick={() => handleRefund(p.id)}
                                  className="inline-flex items-center gap-1.5 h-7 px-2.5 rounded-[6px] border border-neutral-900/12 bg-white hover:bg-[#F4F4F5] text-[#171717] text-[12px] font-medium transition-colors duration-150 cursor-pointer"
                                >
                                  <RotateCcw className="w-3.5 h-3.5 text-[#525252]" strokeWidth={1.5} />
                                  <span>Refund</span>
                                </button>
                              ) : (
                                <span className="text-[#737373]">—</span>
                              )}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                      <PaginationBar
                        page={paymentsPage}
                        totalPages={paymentsTotalPages}
                        totalCount={paymentsTotalCount}
                        onPageChange={setPaymentsPage}
                      />
                    </div>
                  )}
                </div>
              </div>
            )}

            {/* ==================== PAYMOB TAB ==================== */}
            {tab === 'paymob' && (
              <div key="paymob" className="space-y-6 animate-swiss-enter">
                {/* Quiet Configuration Header Strip */}
                <div className="rounded-[12px] bg-white border border-neutral-900/8 px-5 py-4 shadow-[0_1px_2px_rgba(0,0,0,0.04)] flex flex-wrap items-center justify-between gap-4">
                  <div className="flex items-center gap-3">
                    <span
                      className={`w-2 h-2 rounded-full ${
                        paymobConfig?.isLiveConfigured ? 'bg-[#15803D]' : 'bg-[#B45309]'
                      }`}
                    />
                    <div>
                      <p className="text-[14px] font-medium text-[#171717]">
                        Paymob Accept Intention API v1 ·{' '}
                        <span className="text-[#525252] font-normal">
                          {paymobConfig?.isLiveConfigured ? 'Live / Test keys connected' : 'Sandbox simulator'}
                        </span>
                      </p>
                      <p className="text-[12px] text-[#737373]">
                        Supports EGP, USD, SAR, AED · Cards and Mobile Wallets · 20-field HMAC-SHA512 signature verification
                      </p>
                    </div>
                  </div>
                  <code className="font-mono text-[12px] px-2.5 py-1 rounded-[6px] bg-[#F4F4F5] border border-neutral-900/8 text-[#525252]">
                    POST {paymobConfig?.webhookEndpoint ?? '/api/webhooks/paymob'}?hmac=…
                  </code>
                </div>

                <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
                  {/* Left Form (4 cols) */}
                  <form
                    onSubmit={handleInitiatePaymob}
                    className="lg:col-span-4 rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-4 h-fit"
                  >
                    <h2 className="text-[15px] font-medium text-[#171717]">Create Paymob intention</h2>

                    {/* Segmented Rail Switch */}
                    <div className="grid grid-cols-2 p-1 rounded-[9px] bg-[#F4F4F5] border border-neutral-900/8 gap-1">
                      <button
                        type="button"
                        onClick={() => setPmWallet(false)}
                        className={`flex items-center justify-center gap-2 h-8 rounded-[6px] text-[12px] font-medium transition-colors duration-150 cursor-pointer ${
                          !pmWallet
                            ? 'bg-white text-[#171717] shadow-[0_1px_2px_rgba(0,0,0,0.06)]'
                            : 'text-[#525252] hover:text-[#171717]'
                        }`}
                      >
                        <CreditCard className="w-3.5 h-3.5" strokeWidth={1.5} />
                        <span>Card (3DS)</span>
                      </button>
                      <button
                        type="button"
                        onClick={() => setPmWallet(true)}
                        className={`flex items-center justify-center gap-2 h-8 rounded-[6px] text-[12px] font-medium transition-colors duration-150 cursor-pointer ${
                          pmWallet
                            ? 'bg-white text-[#171717] shadow-[0_1px_2px_rgba(0,0,0,0.06)]'
                            : 'text-[#525252] hover:text-[#171717]'
                        }`}
                      >
                        <Smartphone className="w-3.5 h-3.5" strokeWidth={1.5} />
                        <span>Mobile wallet</span>
                      </button>
                    </div>

                    <div className="space-y-3 text-[13px]">
                      <Field label="Merchant">
                        <select
                          value={selectedMerchantId}
                          onChange={(e) => setSelectedMerchantId(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                        >
                          {merchants.map((m) => (
                            <option key={m.id} value={m.id}>
                              {m.businessName}
                            </option>
                          ))}
                        </select>
                      </Field>

                      <div className="grid grid-cols-3 gap-2">
                        <div className="col-span-2">
                          <Field label="Amount">
                            <input
                              required
                              type="number"
                              step="0.01"
                              value={pmAmount}
                              onChange={(e) => setPmAmount(e.target.value)}
                              className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 font-mono tabular-nums text-[#171717]"
                            />
                          </Field>
                        </div>
                        <Field label="Currency">
                          <select
                            value={pmCurrency}
                            onChange={(e) => setPmCurrency(e.target.value)}
                            className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-2.5 font-mono text-[#171717]"
                          >
                            <option value="EGP">EGP</option>
                            <option value="USD">USD</option>
                            <option value="SAR">SAR</option>
                            <option value="AED">AED</option>
                          </select>
                        </Field>
                      </div>

                      <div className="grid grid-cols-2 gap-2">
                        <Field label="First name">
                          <input
                            required
                            value={pmFirstName}
                            onChange={(e) => setPmFirstName(e.target.value)}
                            className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                          />
                        </Field>
                        <Field label="Last name">
                          <input
                            required
                            value={pmLastName}
                            onChange={(e) => setPmLastName(e.target.value)}
                            className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                          />
                        </Field>
                      </div>

                      <Field label="Phone number">
                        <input
                          required
                          value={pmPhone}
                          onChange={(e) => setPmPhone(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 font-mono text-[#171717]"
                        />
                      </Field>

                      <Field label="Customer email">
                        <input
                          required
                          type="email"
                          value={pmEmail}
                          onChange={(e) => setPmEmail(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                        />
                      </Field>

                      <Field label="Order reference">
                        <input
                          value={pmDesc}
                          onChange={(e) => setPmDesc(e.target.value)}
                          className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                        />
                      </Field>

                      <button
                        disabled={pmLoading}
                        type="submit"
                        className="w-full h-9 rounded-[8px] bg-[#171717] hover:bg-[#2E2E2E] active:scale-[0.98] disabled:opacity-50 font-medium text-white text-[13px] transition-[background-color,transform] duration-150 cursor-pointer"
                      >
                        {pmLoading ? 'Creating intention...' : `Create checkout (${pmAmount} ${pmCurrency})`}
                      </button>
                    </div>
                  </form>

                  {/* Right Column (8 cols) */}
                  <div className="lg:col-span-8 space-y-5">
                    {lastPaymobCheckout && (
                      <div className="rounded-[12px] bg-white border border-neutral-900/12 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-3">
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <h3 className="text-[14px] font-medium text-[#171717]">Active checkout session</h3>
                          <code className="font-mono text-[12px] text-[#525252]">{lastPaymobCheckout.intentionId}</code>
                        </div>
                        <div className="rounded-[8px] bg-[#F4F4F5] border border-neutral-900/8 p-3 font-mono text-[12px] text-[#525252] break-all">
                          {lastPaymobCheckout.checkoutUrl}
                        </div>
                        <div className="flex flex-wrap items-center gap-2 pt-1">
                          {paymobConfig?.isLiveConfigured && (
                            <a
                              href={lastPaymobCheckout.checkoutUrl}
                              target="_blank"
                              rel="noreferrer"
                              className="inline-flex items-center gap-1.5 h-8 px-3 rounded-[8px] bg-[#171717] hover:bg-[#2E2E2E] text-[12px] font-medium text-white"
                            >
                              <span>Open Paymob checkout</span>
                              <ExternalLink className="w-3.5 h-3.5" strokeWidth={1.5} />
                            </a>
                          )}
                          <button
                            onClick={() => handleSimulatePaymobWebhook(lastPaymobCheckout.payment.id, true)}
                            className="inline-flex items-center gap-1.5 h-8 px-3 rounded-[8px] bg-[#0E7C5B] hover:bg-[#0B6349] active:scale-[0.98] text-[12px] font-medium text-white transition-[background-color,transform] duration-150 cursor-pointer"
                          >
                            <Webhook className="w-3.5 h-3.5" strokeWidth={1.5} />
                            <span>Send signed success webhook</span>
                          </button>
                          <button
                            onClick={() => handleSimulatePaymobWebhook(lastPaymobCheckout.payment.id, false)}
                            className="inline-flex items-center gap-1.5 h-8 px-3 rounded-[8px] bg-white border border-neutral-900/12 hover:bg-[#F4F4F5] text-[12px] font-medium text-[#525252] cursor-pointer"
                          >
                            Send declined webhook
                          </button>
                        </div>
                      </div>
                    )}

                    {lastWebhookResult && (
                      <div className="rounded-[12px] bg-white border border-[#0E7C5B]/30 px-5 py-3.5 space-y-1">
                        <div className="flex flex-wrap items-center justify-between gap-2 text-[12px]">
                          <span className="font-medium text-[#0B6349] inline-flex items-center gap-1.5">
                            <ShieldCheck className="w-4 h-4 text-[#0E7C5B]" strokeWidth={1.5} />
                            <span>HMAC-SHA512 signature verified</span>
                          </span>
                          <code className="font-mono text-[#525252]">{lastWebhookResult.computedHmacPreview}</code>
                        </div>
                        <p className="text-[13px] text-[#525252]">{lastWebhookResult.message}</p>
                      </div>
                    )}

                    <div className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden">
                      <div className="px-5 py-4 border-b border-neutral-900/8 flex items-center justify-between">
                        <h3 className="text-[15px] font-medium text-[#171717]">Paymob sessions</h3>
                        <span className="font-mono text-[12px] text-[#737373]">{paymobPayments.length} records</span>
                      </div>
                      {paymobPayments.length === 0 ? (
                        <div className="p-8 text-center text-[13px] text-[#737373]">
                          Create a Paymob intention on the left to test the checkout and HMAC-SHA512 webhook settlement cycle.
                        </div>
                      ) : (
                        <div className="divide-y divide-neutral-900/6">
                          {paymobPayments.map((p) => (
                            <div
                              key={p.id}
                              className="px-5 py-3.5 flex flex-wrap items-center justify-between gap-3 hover:bg-[#F4F4F5]/60 transition-colors duration-150"
                            >
                              <div>
                                <div className="flex items-center gap-2.5">
                                  <span className="text-[13px] font-medium text-[#171717]">
                                    {p.customerName || p.customerEmail}
                                  </span>
                                  <StatusTag status={p.status} />
                                  <span className="font-mono text-[11px] text-[#737373]">{p.method}</span>
                                </div>
                                <p className="font-mono text-[12px] text-[#737373] mt-0.5">
                                  {p.merchantName} · {p.externalReference || 'Pending reference'}
                                </p>
                              </div>
                              <div className="flex items-center gap-3">
                                <span className="font-mono text-[14px] font-medium tabular-nums text-[#171717]">
                                  {fmtMoney(p.amount, p.currency)}
                                </span>
                                {p.status === 'Pending' && (
                                  <div className="flex items-center gap-1.5">
                                    <button
                                      onClick={() => handleSimulatePaymobWebhook(p.id, true)}
                                      className="h-7 px-2.5 rounded-[6px] bg-[#0E7C5B] hover:bg-[#0B6349] text-white text-[12px] font-medium cursor-pointer"
                                    >
                                      Approve
                                    </button>
                                    <button
                                      onClick={() => handleSimulatePaymobWebhook(p.id, false)}
                                      className="h-7 px-2.5 rounded-[6px] bg-white border border-neutral-900/12 hover:bg-[#F4F4F5] text-[#525252] text-[12px] font-medium cursor-pointer"
                                    >
                                      Decline
                                    </button>
                                  </div>
                                )}
                              </div>
                            </div>
                          ))}
                        </div>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            )}

            {/* ==================== GENERAL LEDGER TAB ==================== */}
            {tab === 'ledger' && loading && accounts.length === 0 && (
              <div className="space-y-6">
                <TableSectionSkeleton rows={5} />
                <TableSectionSkeleton rows={4} />
              </div>
            )}

            {tab === 'ledger' && (!loading || accounts.length > 0) && (
              <div key="ledger" className="space-y-6 animate-swiss-enter">
                {/* Row-Level Security (RLS) Policy Matrix across all 6 tables */}
                {rlsStatus && (
                  <section className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden">
                    <div className="px-5 py-4 border-b border-neutral-900/8 flex flex-wrap items-center justify-between gap-2">
                      <div className="flex items-center gap-2">
                        <Lock className="w-4 h-4 text-[#0E7C5B]" strokeWidth={1.5} />
                        <h2 className="text-[15px] font-medium text-[#171717]">Row-level security (RLS) policies</h2>
                      </div>
                      <span className="font-mono text-[12px] text-[#0B6349]">
                        Scope: {rlsStatus.currentMerchantName ?? 'PlatformAdmin'} · {rlsStatus.policies.length}/6 tables enforced
                      </span>
                    </div>
                    <div className="overflow-x-auto">
                      <table className="w-full text-left text-[13px]">
                        <thead className="bg-[#FAFAFA] text-[12px] font-medium text-[#737373] border-b border-neutral-900/8">
                          <tr>
                            <th className="px-5 py-2.5 font-medium">Table</th>
                            <th className="px-4 py-2.5 font-medium">Policy rule</th>
                            <th className="px-4 py-2.5 font-medium">Immutability</th>
                            <th className="px-5 py-2.5 font-medium text-right">Status</th>
                          </tr>
                        </thead>
                        <tbody className="divide-y divide-neutral-900/6">
                          {rlsStatus.policies.map((pol) => (
                            <tr key={pol.tableName} className="hover:bg-[#F4F4F5]/60 transition-colors duration-150">
                              <td className="px-5 py-2.5">
                                <code className="font-mono text-[12px] px-2 py-0.5 rounded-[5px] bg-[#F4F4F5] border border-neutral-900/8 text-[#171717]">
                                  {pol.tableName}
                                </code>
                              </td>
                              <td className="px-4 py-2.5 text-[#525252]">{pol.isolationRule}</td>
                              <td className="px-4 py-2.5 font-mono text-[12px] text-[#737373]">
                                {pol.appendOnlyImmutable ? 'Append-only (No UPDATE/DELETE)' : 'Tenant-scoped writes'}
                              </td>
                              <td className="px-5 py-2.5 text-right">
                                <span className="inline-flex items-center gap-1.5 text-[12px] font-medium text-[#0B6349]">
                                  <span className="w-1.5 h-1.5 rounded-full bg-[#0E7C5B]" />
                                  Force RLS
                                </span>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  </section>
                )}

                {/* Chart of Accounts Table */}
                <section className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden">
                  <div className="px-5 py-4 border-b border-neutral-900/8 flex items-center justify-between">
                    <h2 className="text-[15px] font-medium text-[#171717]">Chart of accounts</h2>
                    <span className="font-mono text-[12px] text-[#737373]">{accounts.length} active accounts</span>
                  </div>
                  <div className="overflow-x-auto">
                    <table className="w-full text-left text-[13px]">
                      <thead className="bg-[#FAFAFA] text-[12px] font-medium text-[#737373] border-b border-neutral-900/8">
                        <tr>
                          <th className="px-5 py-3 font-medium">Account code</th>
                          <th className="px-4 py-3 font-medium">Account name</th>
                          <th className="px-4 py-3 font-medium">Type</th>
                          <th className="px-4 py-3 font-medium">Role</th>
                          <th className="px-5 py-3 font-medium text-right">Balance</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-neutral-900/6">
                        {accounts.map((acc) => (
                          <tr key={acc.id} className="hover:bg-[#F4F4F5]/60 transition-colors duration-150">
                            <td className="px-5 py-3">
                              <code className="font-mono text-[12px] px-2 py-0.5 rounded-[5px] bg-[#F4F4F5] border border-neutral-900/8 text-[#171717]">
                                {acc.accountNumber}
                              </code>
                            </td>
                            <td className="px-4 py-3 font-medium text-[#171717]">{acc.name}</td>
                            <td className="px-4 py-3 text-[#525252]">{acc.type}</td>
                            <td className="px-4 py-3 text-[#737373]">{acc.role}</td>
                            <td className="px-5 py-3 text-right font-mono font-medium tabular-nums text-[#171717]">
                              {fmtMoney(acc.currentBalance, acc.currency)}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </section>

                {/* Immutable Journal Entries */}
                <section className="space-y-4">
                  <div className="flex items-center justify-between">
                    <h2 className="text-[15px] font-medium text-[#171717]">Journal entries</h2>
                    <span className="font-mono text-[12px] text-[#737373]">
                      {ledgerTotalCount} balanced journals · Page {ledgerPage} of {ledgerTotalPages}
                    </span>
                  </div>

                  {ledgerTxs.map((tx) => (
                    <div
                      key={tx.id}
                      className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden"
                    >
                      <div className="px-5 py-3 bg-[#FAFAFA] border-b border-neutral-900/8 flex flex-wrap items-center justify-between gap-2">
                        <div className="flex items-center gap-3">
                          <code className="font-mono text-[12px] font-medium text-[#0B6349]">{tx.referenceNumber}</code>
                          <span className="text-[13px] font-medium text-[#171717]">{tx.description}</span>
                        </div>
                        <div className="flex items-center gap-3 font-mono text-[12px] tabular-nums text-[#525252]">
                          <span>
                            DR {fmtMoney(tx.totalDebit, tx.entries[0]?.currency ?? 'USD')} = CR{' '}
                            {fmtMoney(tx.totalCredit, tx.entries[0]?.currency ?? 'USD')}
                          </span>
                          {tx.isBalanced && (
                            <span className="inline-flex items-center gap-1 font-sans text-[#0B6349] font-medium">
                              <span className="w-1.5 h-1.5 rounded-full bg-[#0E7C5B]" />
                              Balanced
                            </span>
                          )}
                        </div>
                      </div>

                      <table className="w-full text-[13px]">
                        <tbody className="divide-y divide-neutral-900/6">
                          {tx.entries.map((entry) => (
                            <tr key={entry.id} className="hover:bg-[#F4F4F5]/50 transition-colors duration-150">
                              <td className="px-5 py-2.5 w-28">
                                {entry.entryType === 'Debit' ? (
                                  <span className="inline-flex items-center gap-1.5 font-mono text-[12px] text-[#525252]">
                                    <ArrowUpRight className="w-3.5 h-3.5 text-[#737373]" strokeWidth={1.5} />
                                    Debit
                                  </span>
                                ) : (
                                  <span className="inline-flex items-center gap-1.5 font-mono text-[12px] text-[#0B6349]">
                                    <ArrowDownLeft className="w-3.5 h-3.5 text-[#0E7C5B]" strokeWidth={1.5} />
                                    Credit
                                  </span>
                                )}
                              </td>
                              <td className="px-4 py-2.5">
                                <span className="font-mono text-[12px] text-[#737373] mr-2.5">
                                  {entry.accountNumber}
                                </span>
                                <span className="text-[#171717]">{entry.accountName}</span>
                              </td>
                              <td className="px-4 py-2.5 text-[12px] text-[#737373]">{entry.description}</td>
                              <td className="px-5 py-2.5 text-right font-mono font-medium tabular-nums text-[#171717]">
                                {fmtMoney(entry.amount, entry.currency)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  ))}
                  {ledgerTotalPages > 1 && (
                    <div className="rounded-[12px] bg-white border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)] overflow-hidden">
                      <PaginationBar
                        page={ledgerPage}
                        totalPages={ledgerTotalPages}
                        totalCount={ledgerTotalCount}
                        onPageChange={setLedgerPage}
                      />
                    </div>
                  )}
                </section>
              </div>
            )}

            {/* ==================== MERCHANTS TAB ==================== */}
            {tab === 'merchants' && (
              <div key="merchants" className="grid grid-cols-1 lg:grid-cols-12 gap-6 animate-swiss-enter">
                <form
                  onSubmit={handleCreateMerchant}
                  className="lg:col-span-4 rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] space-y-4 h-fit"
                >
                  <div>
                    <h2 className="text-[15px] font-medium text-[#171717]">Onboard merchant</h2>
                    <p className="text-[12px] text-[#737373] mt-1">
                      Generates an API key and provisions isolated Available and Pending ledger accounts.
                    </p>
                  </div>

                  <div className="space-y-3 text-[13px]">
                    <Field label="Business name">
                      <input
                        required
                        type="text"
                        placeholder="DeltaPay Cloud"
                        value={newBizName}
                        onChange={(e) => setNewBizName(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      />
                    </Field>
                    <Field label="Finance email">
                      <input
                        required
                        type="email"
                        placeholder="finance@deltapay.io"
                        value={newBizEmail}
                        onChange={(e) => setNewBizEmail(e.target.value)}
                        className="w-full h-9 rounded-[8px] bg-white border border-neutral-900/14 px-3 text-[#171717]"
                      />
                    </Field>
                    <button
                      disabled={creatingMerchant}
                      type="submit"
                      className="w-full h-9 rounded-[8px] bg-[#171717] hover:bg-[#2E2E2E] active:scale-[0.98] disabled:opacity-50 font-medium text-white text-[13px] inline-flex items-center justify-center gap-1.5 transition-[background-color,transform] duration-150 cursor-pointer"
                    >
                      <Plus className="w-4 h-4" strokeWidth={1.5} />
                      <span>{creatingMerchant ? 'Provisioning...' : 'Create merchant'}</span>
                    </button>
                  </div>
                </form>

                <div className="lg:col-span-8">
                  {loading && merchants.length === 0 ? (
                    <CardsGridSkeleton count={4} />
                  ) : (
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                  {merchants.map((m) => (
                    <div
                      key={m.id}
                      className="rounded-[12px] bg-white border border-neutral-900/8 p-5 shadow-[0_1px_2px_rgba(0,0,0,0.04)] flex flex-col justify-between gap-4"
                    >
                      <div className="flex items-start justify-between gap-2">
                        <div>
                          <h3 className="text-[15px] font-medium text-[#171717]">{m.businessName}</h3>
                          <p className="text-[12px] text-[#737373] mt-0.5">{m.email}</p>
                        </div>
                        <span className="inline-flex items-center gap-1.5 text-[12px] font-medium text-[#0B6349]">
                          <span className="w-1.5 h-1.5 rounded-full bg-[#0E7C5B]" />
                          Active
                        </span>
                      </div>

                      <div className="grid grid-cols-2 gap-4 py-3 border-y border-neutral-900/6">
                        <div>
                          <p className="text-[12px] text-[#737373]">Available balance</p>
                          <p className="text-[20px] font-mono font-medium tabular-nums text-[#171717] mt-1">
                            {fmtMoney(m.availableBalance, m.defaultCurrency)}
                          </p>
                        </div>
                        <div>
                          <p className="text-[12px] text-[#737373]">Fee schedule</p>
                          <p className="text-[14px] font-mono tabular-nums text-[#525252] mt-2">
                            {m.platformFeePercentage}% + ${m.fixedFeeAmount.toFixed(2)}
                          </p>
                        </div>
                      </div>

                      <div className="flex items-center justify-between gap-2 rounded-[8px] bg-[#F4F4F5] border border-neutral-900/8 px-3 h-9">
                        <code className="text-[12px] font-mono text-[#525252] truncate">{m.apiKey}</code>
                        <button
                          onClick={() => copyText(m.apiKey)}
                          className="text-[#525252] hover:text-[#171717] cursor-pointer shrink-0 p-1"
                          title="Copy API key"
                        >
                          {copiedKey === m.apiKey ? (
                            <Check className="w-3.5 h-3.5 text-[#0E7C5B]" strokeWidth={1.5} />
                          ) : (
                            <Copy className="w-3.5 h-3.5" strokeWidth={1.5} />
                          )}
                        </button>
                      </div>
                    </div>
                  ))}
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>
        </main>
      </div>
    </div>
  );
}

function NavRow({
  active,
  label,
  icon: Icon,
  onClick,
}: {
  active: boolean;
  label: string;
  icon: typeof LayoutDashboard;
  onClick: () => void;
}) {
  return (
    <button
      onClick={onClick}
      className={`w-full h-9 px-2.5 rounded-[8px] flex items-center gap-2.5 text-[14px] transition-colors duration-150 cursor-pointer ${
        active
          ? 'bg-white text-[#171717] font-medium border border-neutral-900/8 shadow-[0_1px_2px_rgba(0,0,0,0.04)]'
          : 'text-[#525252] hover:text-[#171717] hover:bg-neutral-900/5 border border-transparent font-normal'
      }`}
    >
      <Icon
        className={`w-4 h-4 shrink-0 ${active ? 'text-[#0E7C5B]' : 'text-[#737373]'}`}
        strokeWidth={1.5}
      />
      <span className="truncate">{label}</span>
    </button>
  );
}

function StatCell({
  label,
  value,
  meta,
  highlight = false,
}: {
  label: string;
  value: string;
  meta: string;
  highlight?: boolean;
}) {
  return (
    <div className="p-5">
      <p className="text-[13px] text-[#525252]">{label}</p>
      <p
        className={`text-[28px] leading-none font-mono font-medium tabular-nums mt-3 ${
          highlight ? 'text-[#0B6349]' : 'text-[#171717]'
        }`}
      >
        {value}
      </p>
      <p className="text-[12px] text-[#737373] mt-2.5">{meta}</p>
    </div>
  );
}

function StatusTag({ status }: { status: Payment['status'] }) {
  const dotColors: Record<Payment['status'], string> = {
    Succeeded: 'bg-[#15803D]',
    Failed: 'bg-[#DC2626]',
    Refunded: 'bg-[#B45309]',
    Pending: 'bg-[#737373]',
    Processing: 'bg-[#0E7C5B]',
  };
  const textColors: Record<Payment['status'], string> = {
    Succeeded: 'text-[#15803D]',
    Failed: 'text-[#DC2626]',
    Refunded: 'text-[#B45309]',
    Pending: 'text-[#525252]',
    Processing: 'text-[#0B6349]',
  };
  return (
    <span className={`inline-flex items-center gap-1.5 text-[12px] font-medium ${textColors[status]}`}>
      <span className={`w-1.5 h-1.5 rounded-full ${dotColors[status]}`} />
      <span>{status}</span>
    </span>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <label className="block text-[12px] font-medium text-[#525252] mb-1.5">{label}</label>
      {children}
    </div>
  );
}

function PaginationBar({
  page,
  totalPages,
  totalCount,
  onPageChange,
}: {
  page: number;
  totalPages: number;
  totalCount: number;
  onPageChange: (next: number) => void;
}) {
  return (
    <div className="px-5 py-3 border-t border-neutral-900/8 bg-[#FAFAFA] flex items-center justify-between gap-3 text-[12px]">
      <span className="font-mono tabular-nums text-[#737373]">
        Page {page} of {totalPages} · {totalCount} records
      </span>
      <div className="flex items-center gap-2">
        <button
          disabled={page <= 1}
          onClick={() => onPageChange(page - 1)}
          className="h-7 px-2.5 rounded-[6px] bg-white border border-neutral-900/12 hover:bg-[#F4F4F5] disabled:opacity-40 text-[#171717] font-medium cursor-pointer disabled:cursor-not-allowed"
        >
          Previous
        </button>
        <button
          disabled={page >= totalPages}
          onClick={() => onPageChange(page + 1)}
          className="h-7 px-2.5 rounded-[6px] bg-white border border-neutral-900/12 hover:bg-[#F4F4F5] disabled:opacity-40 text-[#171717] font-medium cursor-pointer disabled:cursor-not-allowed"
        >
          Next
        </button>
      </div>
    </div>
  );
}

/**
 * Precision Swiss SVG Settlement Chart:
 * Muted horizontal gridlines, right-aligned tabular figures,
 * neutral bars with single Deep Emerald accent on the peak settlement day.
 */
function SettlementVolumeChart({ series }: { series: VolumePoint[] }) {
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);
  const maxVal = Math.max(...series.map((s) => s.volume), 500);
  const niceMax = Math.ceil(maxVal / 500) * 500;
  const peakIdx = series.reduce((best, cur, idx) => (cur.volume > (series[best]?.volume ?? 0) ? idx : best), 0);
  const ticks = [niceMax, niceMax * 0.66, niceMax * 0.33, 0];

  const activePoint = hoveredIdx !== null ? series[hoveredIdx] : series[peakIdx];

  return (
    <div className="space-y-4">
      {/* Calm numeric readout bar */}
      <div className="flex flex-wrap items-baseline justify-between gap-2 pb-3 border-b border-neutral-900/6">
        <div className="flex items-baseline gap-3">
          <span className="font-mono text-[22px] font-medium tabular-nums text-[#171717]">
            {activePoint ? fmtMoney(activePoint.volume) : '$0.00'}
          </span>
          <span className="text-[12px] text-[#737373]">
            {activePoint ? `${activePoint.label} · ${activePoint.count} settled` : ''}
          </span>
        </div>
        <span className="font-mono text-[12px] tabular-nums text-[#525252]">
          Fees {activePoint ? fmtMoney(activePoint.fees) : '$0.00'}
        </span>
      </div>

      {/* Chart Area (260px height) */}
      <div className="relative h-[260px] flex gap-4 pt-2">
        {/* Y-Axis Labels */}
        <div className="flex flex-col justify-between pb-6 text-right font-mono text-[11px] tabular-nums text-[#737373] w-14 shrink-0">
          {ticks.map((t, i) => (
            <span key={i}>{t === 0 ? '$0' : `$${Math.round(t).toLocaleString()}`}</span>
          ))}
        </div>

        {/* Grid + Bars */}
        <div className="relative flex-1 flex flex-col">
          {/* Horizontal hairlines */}
          <div className="absolute inset-0 bottom-6 flex flex-col justify-between pointer-events-none">
            {ticks.map((_, i) => (
              <div key={i} className="w-full border-t border-neutral-900/6" />
            ))}
          </div>

          <div className="relative flex-1 flex items-end justify-between gap-3 sm:gap-5 px-2">
            {series.map((pt, idx) => {
              const pct = pt.volume > 0 ? Math.max((pt.volume / niceMax) * 100, 4) : 1.5;
              const isPeak = idx === peakIdx && pt.volume > 0;
              const isHovered = hoveredIdx === idx;
              return (
                <div
                  key={pt.label}
                  onMouseEnter={() => setHoveredIdx(idx)}
                  onMouseLeave={() => setHoveredIdx(null)}
                  className="flex-1 h-full flex flex-col justify-end items-center cursor-pointer"
                >
                  <div className="w-full flex-1 flex items-end justify-center">
                    <div
                      style={{ height: `${pct}%` }}
                      className={`w-full max-w-[44px] rounded-t-[4px] transition-colors duration-150 ${
                        isPeak
                          ? 'bg-[#0E7C5B]'
                          : isHovered
                            ? 'bg-[#525252]'
                            : pt.volume > 0
                              ? 'bg-[#D4D4D8]'
                              : 'bg-neutral-900/8'
                      }`}
                    />
                  </div>
                </div>
              );
            })}
          </div>

          {/* X-Axis Day Labels */}
          <div className="h-6 flex items-end justify-between gap-3 sm:gap-5 px-2">
            {series.map((pt, idx) => (
              <span
                key={pt.label}
                className={`flex-1 text-center font-mono text-[11px] ${
                  hoveredIdx === idx || (hoveredIdx === null && idx === peakIdx)
                    ? 'text-[#171717] font-medium'
                    : 'text-[#737373]'
                }`}
              >
                {pt.label}
              </span>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
