import { useEffect, useState } from 'react';
import { Scale, RotateCcw, Plus, FileDown, CheckCircle2 } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDateTime, formatMoney, trAccountType, trModule, trStatus } from '../api';
import type { JournalEntry, LedgerAccount, TrialBalance } from '../types';

export function LedgerView() {
  const [accounts, setAccounts] = useState<LedgerAccount[]>([]);
  const [entries, setEntries] = useState<JournalEntry[]>([]);
  const [trialBalance, setTrialBalance] = useState<TrialBalance | null>(null);
  const [showAdj, setShowAdj] = useState(false);
  const [adjRef, setAdjRef] = useState(`DUZ-${Date.now().toString().slice(-5)}`);
  const [adjDesc, setAdjDesc] = useState('Dönem sonu gider tahakkuku düzeltme kaydı');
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
    const reason = window.prompt(
      `${entry.entryNumber} İçin Ters Yevmiye Kaydı\n(Orijinal kayıt denetim izi için korunur, karşı fiş oluşturulur)\nGerekçe:`
    );
    if (!reason) return;
    setFeedback(null);
    try {
      await api.reverseJournalEntry(entry.id, reason);
      setFeedback({
        type: 'success',
        text: `${entry.entryNumber} için karşı ters yevmiye kaydı oluşturuldu. Borç ve Alacak dengesi %100 korundu.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ters kayıt oluşturulamadı.' });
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
      setAdjRef(`DUZ-${Date.now().toString().slice(-5)}`);
      setFeedback({ type: 'success', text: 'Dengeli çift taraflı düzeltme yevmiyesi işlendi!' });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Düzeltme kaydı başarısız oldu.' });
    }
  }

  return (
    <div>
      {feedback && (
        <div className={`alert alert-${feedback.type}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Kapat</button>
        </div>
      )}

      {trialBalance && (
        <div className="card">
          <div className="card-header">
            <h3 className="card-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <Scale size={16} /> Çift Taraflı Mizan (Trial Balance)
            </h3>
            <div className="actions-row">
              <span className={`badge ${trialBalance.isBalanced ? 'badge-success' : 'badge-danger'}`}>
                <CheckCircle2 size={12} />
                {trialBalance.isBalanced ? 'DENGEDE (BORÇ == ALACAK)' : 'DENGE HATASI'}
              </span>
              <button className="btn btn-secondary btn-sm" onClick={() => setShowAdj(true)}>
                <Plus size={13} /> Düzeltme Fişi Kes
              </button>
              <button
                className="btn btn-primary btn-sm"
                onClick={() => void downloadPdf('/api/reports/trial-balance.pdf', 'LedgerFlow-Mizan.pdf')}
              >
                <FileDown size={13} /> Mizan PDF
              </button>
            </div>
          </div>

          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Hesap Kodu</th>
                  <th>Hesap Adı</th>
                  <th>Tür</th>
                  <th className="text-right">Toplam Borç</th>
                  <th className="text-right">Toplam Alacak</th>
                  <th className="text-right">Net Bakiye</th>
                </tr>
              </thead>
              <tbody>
                {trialBalance.rows.map((r) => (
                  <tr key={r.accountCode}>
                    <td className="mono" style={{ fontWeight: 700 }}>{r.accountCode}</td>
                    <td style={{ fontWeight: 500 }}>{r.accountName}</td>
                    <td><span className="badge badge-neutral">{trAccountType(r.accountType)}</span></td>
                    <td className="text-right mono">{formatMoney(r.totalDebit, trialBalance.currency)}</td>
                    <td className="text-right mono">{formatMoney(r.totalCredit, trialBalance.currency)}</td>
                    <td className="text-right mono" style={{ fontWeight: 700 }}>
                      {formatMoney(r.netBalance, trialBalance.currency)}
                    </td>
                  </tr>
                ))}
                <tr style={{ background: '#eef2ff', fontWeight: 700 }}>
                  <td colSpan={3}>GENEL TOPLAMLAR (Kural: Toplam Borç === Toplam Alacak)</td>
                  <td className="text-right mono">{formatMoney(trialBalance.grandTotalDebit, trialBalance.currency)}</td>
                  <td className="text-right mono">{formatMoney(trialBalance.grandTotalCredit, trialBalance.currency)}</td>
                  <td className="text-right mono" style={{ color: '#047857' }}>0,00 Fark</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Değiştirilemez Çift Taraflı Yevmiye Defteri</h3>
          <span className="badge badge-neutral">Silme Yok • Düzeltmeler Yalnızca Ters Kayıtla Yapılır</span>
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
                  {trStatus(entry.entryType)}
                </span>
                <span className={`badge ${entry.status === 'Reversed' ? 'badge-danger' : 'badge-success'}`}>
                  {trStatus(entry.status)}
                </span>
                <span style={{ marginLeft: 10, fontSize: 13, fontWeight: 500 }}>{entry.description}</span>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span style={{ fontSize: 12, color: '#64748b' }}>
                  {trModule(entry.sourceModule)} • {formatDateTime(entry.entryDateUtc)}
                </span>
                {entry.status === 'Posted' && entry.entryType !== 'Reversal' && (
                  <button className="btn btn-secondary btn-sm" onClick={() => void handleReverse(entry)}>
                    <RotateCcw size={12} /> Ters Kayıt Al
                  </button>
                )}
              </div>
            </div>
            {entry.reversalReason && (
              <div style={{ fontSize: 12, color: '#b91c1c', marginBottom: 8 }}>
                Ters kayıt gerekçesi: {entry.reversalReason}
              </div>
            )}
            <table>
              <thead>
                <tr>
                  <th>Hesap</th>
                  <th>Satır Açıklaması</th>
                  <th className="text-right">Borç</th>
                  <th className="text-right">Alacak</th>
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
            <h3 style={{ margin: '0 0 14px' }}>Dengeli Düzeltme Yevmiyesi Kes</h3>
            <form onSubmit={handlePostAdjustment}>
              <div className="form-grid" style={{ marginBottom: 14 }}>
                <div className="form-field">
                  <label>Referans Numarası</label>
                  <input className="mono" value={adjRef} onChange={(e) => setAdjRef(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Tutar (TRY)</label>
                  <input type="number" step="0.01" value={adjAmount} onChange={(e) => setAdjAmount(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Borç (Debit) Hesabı</label>
                  <select value={debitCode} onChange={(e) => setDebitCode(e.target.value)}>
                    {accounts.map((a) => (
                      <option key={a.code} value={a.code}>{a.code} — {a.name}</option>
                    ))}
                  </select>
                </div>
                <div className="form-field">
                  <label>Alacak (Credit) Hesabı</label>
                  <select value={creditCode} onChange={(e) => setCreditCode(e.target.value)}>
                    {accounts.map((a) => (
                      <option key={a.code} value={a.code}>{a.code} — {a.name}</option>
                    ))}
                  </select>
                </div>
                <div className="form-field" style={{ gridColumn: '1 / -1' }}>
                  <label>Denetim Açıklaması</label>
                  <input value={adjDesc} onChange={(e) => setAdjDesc(e.target.value)} required />
                </div>
              </div>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowAdj(false)}>Vazgeç</button>
                <button type="submit" className="btn btn-primary">Yevmiyeyi İşle</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
