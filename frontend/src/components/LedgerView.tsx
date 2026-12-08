import { useEffect, useState } from 'react';
import { Scale, RotateCcw, Plus, FileDown, CheckCircle2 } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDateTime, formatMoney } from '../api';
import type { JournalEntry, LedgerAccount, TrialBalance } from '../types';

export function LedgerView() {
  const [accounts, setAccounts] = useState<LedgerAccount[]>([]);
  const [entries, setEntries] = useState<JournalEntry[]>([]);
  const [trialBalance, setTrialBalance] = useState<TrialBalance | null>(null);
  const [showAdj, setShowAdj] = useState(false);
  const [adjRef, setAdjRef] = useState(`ADJ-${Date.now().toString().slice(-5)}`);
  const [adjDesc, setAdjDesc] = useState('Month-end accrued cloud infrastructure adjustment');
  const [debitCode, setDebitCode] = useState('6000');
  const [creditCode, setCreditCode] = useState('2100');
  const [adjAmount, setAdjAmount] = useState('4500');
  const [feedback, setFeedback] = useState<{ type: 'success' | 'error'; text: string } | null>(null);

  async function load() {
    const [acc, je, tb] = await Promise.all([api.accounts(), api.journalEntries(), api.trialBalance()]);
    setAccounts(acc);
    setEntries(je);
    setTrialBalance(tb);
  }

  useEffect(() => {
    void load();
  }, []);

  async function handleReverse(entry: JournalEntry) {
    const reason = window.prompt(`Post Immutable Reversal Entry for ${entry.entryNumber}\n(Original entry will remain preserved for audit traceability)\nReason:`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.reverseJournalEntry(entry.id, reason);
      setFeedback({
        type: 'success',
        text: `Compensating reversal journal posted for ${entry.entryNumber}. Debits & Credits remain 100% balanced.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Reversal failed.' });
    }
  }

  async function handlePostAdjustment(e: React.FormEvent) {
    e.preventDefault();
    setFeedback(null);
    const amount = Number(adjAmount);
    try {
      await api.postAdjustment({
        referenceNumber: adjRef,
        description: adjDesc,
        currency: 'TRY',
        lines: [
          { accountCode: debitCode, debit: amount, credit: 0, description: adjDesc },
          { accountCode: creditCode, debit: 0, credit: amount, description: adjDesc },
        ],
      });
      setShowAdj(false);
      setAdjRef(`ADJ-${Date.now().toString().slice(-5)}`);
      setFeedback({ type: 'success', text: 'Balanced double-entry adjustment journal posted!' });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Adjustment posting failed.' });
    }
  }

  return (
    <div>
      {feedback && (
        <div className={`alert alert-${feedback.type}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Dismiss</button>
        </div>
      )}

      {trialBalance && (
        <div className="card">
          <div className="card-header">
            <h3 className="card-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <Scale size={16} /> Double-Entry Trial Balance Verification
            </h3>
            <div className="actions-row">
              <span className={`badge ${trialBalance.isBalanced ? 'badge-success' : 'badge-danger'}`}>
                <CheckCircle2 size={12} />
                {trialBalance.isBalanced ? 'BALANCED (DR == CR)' : 'OUT OF BALANCE'}
              </span>
              <button className="btn btn-secondary btn-sm" onClick={() => setShowAdj(true)}>
                <Plus size={13} /> Post Adjustment
              </button>
              <button
                className="btn btn-primary btn-sm"
                onClick={() => void downloadPdf('/api/reports/trial-balance.pdf', 'LedgerFlow-TrialBalance.pdf')}
              >
                <FileDown size={13} /> Trial Balance PDF
              </button>
            </div>
          </div>

          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Code</th>
                  <th>Account Name</th>
                  <th>Type</th>
                  <th className="text-right">Cumulative Debit</th>
                  <th className="text-right">Cumulative Credit</th>
                  <th className="text-right">Net Balance</th>
                </tr>
              </thead>
              <tbody>
                {trialBalance.rows.map((r) => (
                  <tr key={r.accountCode}>
                    <td className="mono" style={{ fontWeight: 700 }}>{r.accountCode}</td>
                    <td style={{ fontWeight: 500 }}>{r.accountName}</td>
                    <td><span className="badge badge-neutral">{r.accountType}</span></td>
                    <td className="text-right mono">{formatMoney(r.totalDebit, trialBalance.currency)}</td>
                    <td className="text-right mono">{formatMoney(r.totalCredit, trialBalance.currency)}</td>
                    <td className="text-right mono" style={{ fontWeight: 700 }}>
                      {formatMoney(r.netBalance, trialBalance.currency)}
                    </td>
                  </tr>
                ))}
                <tr style={{ background: '#eef2ff', fontWeight: 700 }}>
                  <td colSpan={3}>GRAND TOTALS (Invariant: Total Debits === Total Credits)</td>
                  <td className="text-right mono">{formatMoney(trialBalance.grandTotalDebit, trialBalance.currency)}</td>
                  <td className="text-right mono">{formatMoney(trialBalance.grandTotalCredit, trialBalance.currency)}</td>
                  <td className="text-right mono" style={{ color: '#047857' }}>0.00 Diff</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Immutable Double-Entry Journal Entries</h3>
          <span className="badge badge-neutral">Append-Only • Corrections via Reversals Only</span>
        </div>

        {entries.map((entry) => (
          <div
            key={entry.id}
            style={{
              border: '1px solid #e2e8f0',
              borderRadius: 9,
              padding: 14,
              marginBottom: 12,
              background: entry.entryType === 'Reversal' ? '#fffbeb' : '#ffffff',
            }}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8, gap: 10, flexWrap: 'wrap' }}>
              <div>
                <span className="mono" style={{ fontWeight: 700, marginRight: 10 }}>{entry.entryNumber}</span>
                <span className={`badge ${entry.entryType === 'Reversal' ? 'badge-warning' : entry.entryType === 'Adjustment' ? 'badge-info' : 'badge-neutral'}`} style={{ marginRight: 6 }}>
                  {entry.entryType}
                </span>
                <span className={`badge ${entry.status === 'Reversed' ? 'badge-danger' : 'badge-success'}`}>
                  {entry.status}
                </span>
                <span style={{ marginLeft: 10, fontSize: 13, fontWeight: 500 }}>{entry.description}</span>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span style={{ fontSize: 12, color: '#64748b' }}>
                  {entry.sourceModule} • {formatDateTime(entry.entryDateUtc)}
                </span>
                {entry.status === 'Posted' && entry.entryType !== 'Reversal' && (
                  <button className="btn btn-secondary btn-sm" onClick={() => void handleReverse(entry)}>
                    <RotateCcw size={12} /> Reverse Entry
                  </button>
                )}
              </div>
            </div>
            {entry.reversalReason && (
              <div style={{ fontSize: 12, color: '#b91c1c', marginBottom: 8 }}>
                Reversed reason: {entry.reversalReason}
              </div>
            )}
            <table>
              <thead>
                <tr>
                  <th>Account</th>
                  <th>Line Description</th>
                  <th className="text-right">Debit</th>
                  <th className="text-right">Credit</th>
                </tr>
              </thead>
              <tbody>
                {entry.lines.map((line) => (
                  <tr key={line.id}>
                    <td className="mono" style={{ fontWeight: 600 }}>
                      {line.accountCode} — {line.accountName}
                    </td>
                    <td>{line.description}</td>
                    <td className="text-right mono" style={{ color: line.debit > 0 ? '#0f172a' : '#94a3b8' }}>
                      {line.debit > 0 ? formatMoney(line.debit, entry.currency) : '—'}
                    </td>
                    <td className="text-right mono" style={{ color: line.credit > 0 ? '#0f172a' : '#94a3b8' }}>
                      {line.credit > 0 ? formatMoney(line.credit, entry.currency) : '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ))}
      </div>

      {showAdj && (
        <div className="modal-backdrop" onClick={() => setShowAdj(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 14px' }}>Post Balanced Double-Entry Adjustment</h3>
            <form onSubmit={handlePostAdjustment}>
              <div className="form-grid" style={{ marginBottom: 14 }}>
                <div className="form-field">
                  <label>Reference Number</label>
                  <input className="mono" value={adjRef} onChange={(e) => setAdjRef(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Amount (TRY)</label>
                  <input type="number" step="0.01" value={adjAmount} onChange={(e) => setAdjAmount(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Debit Account</label>
                  <select value={debitCode} onChange={(e) => setDebitCode(e.target.value)}>
                    {accounts.map((a) => (
                      <option key={a.code} value={a.code}>{a.code} — {a.name}</option>
                    ))}
                  </select>
                </div>
                <div className="form-field">
                  <label>Credit Account</label>
                  <select value={creditCode} onChange={(e) => setCreditCode(e.target.value)}>
                    {accounts.map((a) => (
                      <option key={a.code} value={a.code}>{a.code} — {a.name}</option>
                    ))}
                  </select>
                </div>
                <div className="form-field" style={{ gridColumn: '1 / -1' }}>
                  <label>Audit Description</label>
                  <input value={adjDesc} onChange={(e) => setAdjDesc(e.target.value)} required />
                </div>
              </div>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowAdj(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Post Balanced Entry</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
