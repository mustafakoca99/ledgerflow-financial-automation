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
import { api, getAuthToken, setAuthToken, trRole } from './api';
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
  { key: 'dashboard', label: 'Genel Bakış', subtitle: 'Nakit Durumu, Borç Yaşlandırma ve Outbox Özeti', icon: LayoutDashboard },
  { key: 'invoices', label: 'Faturalar', subtitle: 'Fatura Girişi, MOD-97 IBAN Kontrolü ve Ters Kayıt', icon: FileText },
  { key: 'approvals', label: 'Onay Süreçleri', subtitle: 'Çok Aşamalı Onay Kuralları ve Görevler Ayrılığı', icon: CheckSquare },
  { key: 'payments', label: 'Ödeme Talimatları', subtitle: 'Idempotent Ödeme Yönetimi ve Mahsup', icon: CreditCard },
  { key: 'ledger', label: 'Çift Taraflı Muhasebe', subtitle: 'Hesap Planı, Mizan ve Değiştirilemez Yevmiye', icon: BookOpen },
  { key: 'reconciliation', label: 'Banka Mutabakatı', subtitle: 'CSV Ekstre İçe Aktarma, Eşleştirme Motoru ve Uyuşmazlıklar', icon: GitCompareArrows },
  { key: 'audit', label: 'Denetim ve Outbox', subtitle: 'SHA-256 Zincirli Denetim İzi ve Olay Kuyruğu', icon: ShieldCheck },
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
    return <div style={{ padding: 40, textAlign: 'center' }}>LedgerFlow Finansal Operasyon Platformu yükleniyor...</div>;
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
            <div className="brand-sub">Finansal Operasyon</div>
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
              <span key={r} className="role-pill">{trRole(r)}</span>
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
            <LogOut size={13} /> Kullanıcı Değiştir / Çıkış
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
            <span className="badge badge-success">Modüler Monolith • .NET 10</span>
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
