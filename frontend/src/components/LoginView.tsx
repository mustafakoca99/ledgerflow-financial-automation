import { useState } from 'react';
import { ShieldCheck, Lock, ArrowRight } from 'lucide-react';
import { api, ApiError, setAuthToken } from '../api';
import type { UserProfile } from '../types';

interface LoginViewProps {
  onAuthenticated: (user: UserProfile) => void;
}

const DEMO_ACCOUNTS = [
  { email: 'admin@ledgerflow.io', label: 'Yönetici (Admin)', role: 'Yönetici, CFO' },
  { email: 'accountant@ledgerflow.io', label: 'Muhasebeci', role: 'Fatura ve Ödeme Oluşturucu' },
  { email: 'manager@ledgerflow.io', label: 'Müdür', role: '1. Kademe Onaylayıcı' },
  { email: 'director@ledgerflow.io', label: 'Finans Direktörü', role: '2. Kademe Onaylayıcı' },
  { email: 'cfo@ledgerflow.io', label: 'CFO', role: '3. Kademe Üst Onay' },
  { email: 'auditor@ledgerflow.io', label: 'Denetçi', role: 'Salt-Okunur Denetim' },
];

export function LoginView({ onAuthenticated }: LoginViewProps) {
  const [email, setEmail] = useState('admin@ledgerflow.io');
  const [password, setPassword] = useState('LedgerFlow123!');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function handleLogin(targetEmail = email, targetPassword = password) {
    setLoading(true);
    setError(null);
    try {
      const res = await api.login(targetEmail, targetPassword);
      setAuthToken(res.accessToken);
      onAuthenticated(res.user);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'LedgerFlow API sunucusuna bağlanılamadı.');
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="login-shell">
      <div className="login-card">
        <div className="login-left">
          <div>
            <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginBottom: 20 }}>
              <div className="brand-mark">LF</div>
              <div>
                <div className="brand-title" style={{ fontSize: 20 }}>LedgerFlow</div>
                <div className="brand-sub">Finansal Operasyon ve Mutabakat Platformu</div>
              </div>
            </div>
            <p style={{ fontSize: 13.5, lineHeight: 1.6, color: '#cbd5e1', marginBottom: 20 }}>
              Çift taraflı muhasebe, idempotent ödeme talimatları, çok aşamalı onay akışı ve otomatik banka mutabakatı sunan finansal operasyon platformu.
            </p>
            <div style={{ fontSize: 11.5, fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', marginBottom: 8 }}>
              Hızlı Giriş (Test Rolleri)
            </div>
            {DEMO_ACCOUNTS.map((acc) => (
              <button
                key={acc.email}
                type="button"
                className="demo-user-btn"
                onClick={() => {
                  setEmail(acc.email);
                  setPassword('LedgerFlow123!');
                  void handleLogin(acc.email, 'LedgerFlow123!');
                }}
              >
                <div>
                  <div style={{ fontWeight: 600 }}>{acc.label}</div>
                  <div style={{ fontSize: 11, color: '#94a3b8' }}>{acc.email}</div>
                </div>
                <span className="role-pill">{acc.role}</span>
              </button>
            ))}
          </div>
          <div style={{ fontSize: 11.5, color: '#64748b', display: 'flex', alignItems: 'center', gap: 6, marginTop: 12 }}>
            <ShieldCheck size={14} /> Silinmeyen Kayıtlar • SHA-256 Denetim Zinciri
          </div>
        </div>

        <div className="login-right">
          <h2 style={{ margin: '0 0 6px', fontSize: 22 }}>LedgerFlow Giriş</h2>
          <p style={{ margin: '0 0 24px', fontSize: 13, color: '#64748b' }}>
            Farklı roller arasında geçiş yaparak çok aşamalı onay ve görevler ayrılığı kurallarını test edebilirsiniz.
          </p>

          {error && <div className="alert alert-error">{error}</div>}

          <form
            onSubmit={(e) => {
              e.preventDefault();
              void handleLogin();
            }}
          >
            <div className="form-field" style={{ marginBottom: 14 }}>
              <label>E-posta Adresi</label>
              <input
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
              />
            </div>

            <div className="form-field" style={{ marginBottom: 20 }}>
              <label>Parola</label>
              <input
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                required
              />
            </div>

            <button
              type="submit"
              className="btn btn-primary"
              style={{ width: '100%', justifyContent: 'center', padding: '10px 16px' }}
              disabled={loading}
            >
              <Lock size={15} />
              {loading ? 'Giriş yapılıyor...' : 'Giriş Yap'}
              <ArrowRight size={15} />
            </button>
          </form>

          <div
            style={{
              marginTop: 24,
              padding: 12,
              background: '#f8fafc',
              borderRadius: 8,
              border: '1px solid #e2e8f0',
              fontSize: 12,
              color: '#475569',
            }}
          >
            <strong>Test Parolası:</strong> <span className="mono">LedgerFlow123!</span>
            <br />
            Sistemdeki tüm finansal hareketler değiştirilemez SHA-256 denetim zincirine kaydedilir.
          </div>
        </div>
      </div>
    </div>
  );
}
