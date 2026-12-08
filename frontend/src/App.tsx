import { useEffect, useState } from 'react';
import {
  LayoutDashboard,
  FileText,
  CheckSquare,
  CreditCard,
  BookOpen,
  GitCompareArrows,
  ShieldCheck,
  LogOut,
} from 'lucide-react';
import { api, getAuthToken, setAuthToken } from './api';
import type { UserProfile } from './types';
import { LoginView } from './components/LoginView';
import { DashboardView } from './components/DashboardView';
import { InvoicesView } from './components/InvoicesView';
import { ApprovalsView } from './components/ApprovalsView';
import { PaymentsView } from './components/PaymentsView';
import { LedgerView } from './components/LedgerView';
import { ReconciliationView } from './components/ReconciliationView';
import { AuditView } from './components/AuditView';

type TabKey = 'dashboard' | 'invoices' | 'approvals' | 'payments' | 'ledger' | 'reconciliation' | 'audit';

const NAV_ITEMS: { key: TabKey; label: string; subtitle: string; icon: typeof LayoutDashboard }[] = [
  { key: 'dashboard', label: 'Executive Overview', subtitle: 'Treasury KPIs, AP Aging & Outbox Telemetry', icon: LayoutDashboard },
  { key: 'invoices', label: 'Invoices', subtitle: 'Vendor Intake, MOD-97 IBAN Validation & Reversals', icon: FileText },
  { key: 'approvals', label: 'Approval Workflow', subtitle: 'Multi-Stage Policy Matrix & Segregation of Duties', icon: CheckSquare },
  { key: 'payments', label: 'Payments', subtitle: 'Idempotent Payment Instructions & Settlement', icon: CreditCard },
  { key: 'ledger', label: 'Double-Entry Ledger', subtitle: 'Chart of Accounts, Trial Balance & Immutable Journals', icon: BookOpen },
  { key: 'reconciliation', label: 'Bank Reconciliation', subtitle: 'CSV Statement Import, Matching Engine & Discrepancies', icon: GitCompareArrows },
  { key: 'audit', label: 'Audit & Outbox', subtitle: 'SHA-256 Hash-Chained Audit Trail & Event Pipeline', icon: ShieldCheck },
];

export function App() {
  const [user, setUser] = useState<UserProfile | null>(null);
  const [bootstrapping, setBootstrapping] = useState(true);
  const [activeTab, setActiveTab] = useState<TabKey>('dashboard');

  useEffect(() => {
    async function restoreSession() {
      if (!getAuthToken()) {
        setBootstrapping(false);
        return;
      }
      try {
        setUser(await api.me());
      } catch {
        setAuthToken(null);
      } finally {
        setBootstrapping(false);
      }
    }
    void restoreSession();
  }, []);

  if (bootstrapping) {
    return <div style={{ padding: 40, textAlign: 'center' }}>Initializing LedgerFlow Financial Operations Platform...</div>;
  }

  if (!user) {
    return <LoginView onAuthenticated={setUser} />;
  }

  const currentNav = NAV_ITEMS.find((n) => n.key === activeTab)!;

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className="sidebar-brand">
          <div className="brand-mark">LF</div>
          <div>
            <div className="brand-title">LedgerFlow</div>
            <div className="brand-sub">{user.companyName}</div>
          </div>
        </div>

        <nav className="sidebar-nav">
          {NAV_ITEMS.map((item) => {
            const Icon = item.icon;
            return (
              <button
                key={item.key}
                className={`nav-item ${activeTab === item.key ? 'active' : ''}`}
                onClick={() => setActiveTab(item.key)}
              >
                <Icon size={17} />
                <span>{item.label}</span>
              </button>
            );
          })}
        </nav>

        <div className="sidebar-footer">
          <div className="user-chip-name">{user.fullName}</div>
          <div className="user-chip-meta">{user.email}</div>
          <div className="role-pills">
            {user.roles.map((r) => (
              <span key={r} className="role-pill">{r}</span>
            ))}
          </div>
          <button
            className="btn btn-secondary btn-sm"
            style={{ width: '100%', justifyContent: 'center' }}
            onClick={() => {
              setAuthToken(null);
              setUser(null);
            }}
          >
            <LogOut size={13} /> Switch User / Sign Out
          </button>
        </div>
      </aside>

      <div className="main-area">
        <header className="topbar">
          <div>
            <h1>{currentNav.label}</h1>
            <div className="topbar-sub">{currentNav.subtitle}</div>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <span className="badge badge-info mono">{user.baseCurrency}</span>
            <span className="badge badge-success">Modular Monolith • .NET 10</span>
          </div>
        </header>

        <main className="content">
          {activeTab === 'dashboard' && <DashboardView />}
          {activeTab === 'invoices' && <InvoicesView />}
          {activeTab === 'approvals' && <ApprovalsView user={user} />}
          {activeTab === 'payments' && <PaymentsView />}
          {activeTab === 'ledger' && <LedgerView />}
          {activeTab === 'reconciliation' && <ReconciliationView />}
          {activeTab === 'audit' && <AuditView />}
        </main>
      </div>
    </div>
  );
}
export default App;
