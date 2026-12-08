import { useState } from 'react';
import { ShieldCheck, Lock, ArrowRight } from 'lucide-react';
import { api, ApiError, setAuthToken } from '../api';
import type { UserProfile } from '../types';

interface LoginViewProps {
  onAuthenticated: (user: UserProfile) => void;
}

const DEMO_ACCOUNTS = [
  { email: 'admin@ledgerflow.io', label: 'Mustafa Yilmaz', role: 'Admin, CFO' },
  { email: 'accountant@ledgerflow.io', label: 'Ayse Demir', role: 'Accountant (Invoice Creator)' },
  { email: 'manager@ledgerflow.io', label: 'Mehmet Kaya', role: 'Manager (Tier 1 Approver)' },
  { email: 'director@ledgerflow.io', label: 'Zeynep Arslan', role: 'FinanceDirector (Tier 2)' },
  { email: 'cfo@ledgerflow.io', label: 'Can Ozturk', role: 'CFO (Tier 3 Approver)' },
  { email: 'auditor@ledgerflow.io', label: 'Elif Sahin', role: 'Auditor (Read-Only)' },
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
      setError(err instanceof ApiError ? err.message : 'Unable to reach LedgerFlow API.');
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
                <div className="brand-sub">Financial Operations &amp; Automation</div>
              </div>
            </div>
            <p style={{ fontSize: 13.5, lineHeight: 1.6, color: '#cbd5e1', marginBottom: 20 }}>
              Enterprise Modular Monolith built with Double-Entry Accounting, Idempotent Payments,
              Multi-Stage Segregation-of-Duties Approvals, and Automated Bank Reconciliation.
            </p>
            <div style={{ fontSize: 11.5, fontWeight: 600, color: '#94a3b8', textTransform: 'uppercase', marginBottom: 8 }}>
              Quick Sign-In (Demo RBAC Personas)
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
            <ShieldCheck size={14} /> Non-destructive Ledger • SHA-256 Audit Chain
          </div>
        </div>

        <div className="login-right">
          <h2 style={{ margin: '0 0 6px', fontSize: 22 }}>Sign in to LedgerFlow</h2>
          <p style={{ margin: '0 0 24px', fontSize: 13, color: '#64748b' }}>
            Switch between Accountant, Manager, Finance Director, and CFO to test Segregation of Duties.
          </p>

          {error && <div className="alert alert-error">{error}</div>}

          <form
            onSubmit={(e) => {
              e.preventDefault();
              void handleLogin();
            }}
          >
            <div className="form-field" style={{ marginBottom: 14 }}>
              <label>Corporate Email</label>
              <input
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
              />
            </div>

            <div className="form-field" style={{ marginBottom: 20 }}>
              <label>Password</label>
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
              {loading ? 'Authenticating...' : 'Sign In'}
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
            <strong>Demo Password:</strong> <span className="mono">LedgerFlow123!</span>
            <br />
            Every action is cryptographically logged to the immutable SHA-256 Audit Trail.
          </div>
        </div>
      </div>
    </div>
  );
}
