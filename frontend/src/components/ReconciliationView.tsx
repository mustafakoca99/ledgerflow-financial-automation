import { useEffect, useState } from 'react';
import { Upload, Play, Link2, FileDown, AlertTriangle } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDate, formatMoney, trStatus, trStrategy } from '../api';
import type { BankTransaction, ReconciliationSummary } from '../types';

const SAMPLE_CSV = `ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference
BNK-TX-9910,${new Date().toISOString().slice(0, 10)},24000.00,TRY,Debit,Tedarikçi D,TR330006100519786457841326,EFT INV-2026-1004 ODEMESI
BNK-TX-9911,${new Date().toISOString().slice(0, 10)},1850.00,TRY,Debit,Tanımsız Banka Kesintisi,TR330006100519786457841326,BANKA MASRAF KESINTISI`;

export function ReconciliationView() {
  const [summary, setSummary] = useState<ReconciliationSummary | null>(null);
  const [showImport, setShowImport] = useState(false);
  const [csvContent, setCsvContent] = useState(SAMPLE_CSV);
  const [bankName, setBankName] = useState('Ana Banka Hesabı');
  const [manualTx, setManualTx] = useState<BankTransaction | null>(null);
  const [selectedPaymentId, setSelectedPaymentId] = useState('');
  const [postVarianceFee, setPostVarianceFee] = useState(true);
  const [manualNotes, setManualNotes] = useState('Banka havale komisyonu farkı onaylandı');
  const [feedback, setFeedback] = useState<{ type: 'success' | 'error'; text: string } | null>(null);

  async function load() {
    setSummary(await api.reconciliationSummary());
  }

  useEffect(() => {
    void load();
  }, []);

  async function handleImportCsv(e: React.FormEvent) {
    e.preventDefault();
    setFeedback(null);
    try {
      await api.importCsvStatement({
        fileName: `ekstre_${Date.now()}.csv`,
        bankName,
        accountIban: 'TR330006100519786457841326',
        csvContent,
        runMatchingImmediately: true,
      });
      setShowImport(false);
      setFeedback({ type: 'success', text: 'Banka ekstresi içe aktarıldı ve otomatik eşleştirme motoru çalıştırıldı!' });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ekstre içe aktarılamadı.' });
    }
  }

  async function handleRunEngine() {
    setFeedback(null);
    try {
      const updated = await api.runMatching();
      setSummary(updated);
      setFeedback({ type: 'success', text: `Eşleştirme motoru tamamlandı. Mutabakat oranı: %${updated.matchRatePercent}.` });
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Eşleştirme başarısız oldu.' });
    }
  }

  async function handleManualMatch(e: React.FormEvent) {
    e.preventDefault();
    if (!manualTx || !selectedPaymentId) return;
    setFeedback(null);
    try {
      await api.manualMatch({
        bankTransactionId: manualTx.id,
        paymentOrderId: selectedPaymentId,
        notes: manualNotes,
        postVarianceAsBankFee: postVarianceFee,
      });
      setManualTx(null);
      setFeedback({
        type: 'success',
        text: 'Manuel mutabakat tamamlandı! Pozitif fark otomatik olarak 6500 Banka Masrafı hesabına işlendi.',
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Manuel eşleştirme başarısız oldu.' });
    }
  }

  if (!summary) return <div className="card">Mutabakat motoru yükleniyor...</div>;

  return (
    <div>
      {feedback && (
        <div className={`alert alert-${feedback.type}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Kapat</button>
        </div>
      )}

      <div className="grid-4">
        <div className="kpi-card">
          <div className="kpi-label">Eşleşme Oranı</div>
          <div className="kpi-value mono">%{summary.matchRatePercent.toFixed(1)}</div>
          <div className="kpi-foot">{summary.autoMatchedCount} otomatik • {summary.manualMatchedCount} manuel</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Eşleşen Toplam Tutar</div>
          <div className="kpi-value mono">{formatMoney(summary.totalMatchedAmount)}</div>
          <div className="kpi-foot">{summary.matches.length} mutabık ödeme</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Açık Uyuşmazlıklar</div>
          <div className="kpi-value mono" style={{ color: summary.discrepancyCount > 0 ? '#b91c1c' : '#047857' }}>
            {summary.discrepancyCount}
          </div>
          <div className="kpi-foot">Toplam fark tutarı: {formatMoney(summary.totalDiscrepancyVariance)}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Bankada Bekleyen Ödemeler</div>
          <div className="kpi-value mono">{summary.unmatchedPaymentsCount}</div>
          <div className="kpi-foot">Sistemde ödenmiş, ekstrede bekleniyor</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Banka Hareketleri ve Uyuşmazlık Analizi</h3>
          <div className="actions-row">
            <button className="btn btn-secondary btn-sm" onClick={() => setShowImport(true)}>
              <Upload size={13} /> CSV Ekstre İçe Aktar
            </button>
            <button className="btn btn-primary btn-sm" onClick={() => void handleRunEngine()}>
              <Play size={13} /> Eşleştirme Motorunu Çalıştır
            </button>
            <button
              className="btn btn-secondary btn-sm"
              onClick={() => void downloadPdf('/api/reports/reconciliation.pdf', 'LedgerFlow-Mutabakat-Raporu.pdf')}
            >
              <FileDown size={13} /> PDF Raporu
            </button>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Banka İşlem No</th>
                <th>Tarih</th>
                <th>Karşı Taraf ve Açıklama</th>
                <th className="text-right">Tutar</th>
                <th>Durum</th>
                <th>Eşleşme Kuralı / Uyuşmazlık Detayı</th>
                <th>İşlem</th>
              </tr>
            </thead>
            <tbody>
              {summary.bankTransactions.map((tx) => (
                <tr key={tx.id}>
                  <td className="mono" style={{ fontWeight: 600 }}>{tx.externalTransactionId}</td>
                  <td>{formatDate(tx.transactionDateUtc)}</td>
                  <td>
                    <div style={{ fontWeight: 600 }}>{tx.counterpartyName}</div>
                    <div className="mono" style={{ fontSize: 11, color: '#64748b' }}>{tx.referenceText}</div>
                  </td>
                  <td className="text-right mono" style={{ fontWeight: 700 }}>
                    {formatMoney(tx.amount, tx.currency)}
                  </td>
                  <td>
                    <span
                      className={`badge ${
                        tx.status === 'AutoMatched' || tx.status === 'ManualMatched'
                          ? 'badge-success'
                          : tx.status === 'Discrepancy'
                            ? 'badge-danger'
                            : 'badge-warning'
                      }`}
                    >
                      {trStatus(tx.status)}
                    </span>
                  </td>
                  <td style={{ fontSize: 12, maxWidth: 340 }}>
                    {tx.discrepancyType ? (
                      <div style={{ color: '#b91c1c' }}>
                        <strong><AlertTriangle size={12} style={{ verticalAlign: 'middle' }} /> {trStrategy(tx.discrepancyType)}:</strong>{' '}
                        {tx.discrepancyDetails}
                      </div>
                    ) : (
                      <span className="mono">
                        {trStrategy(tx.matchStrategy)} (%{Math.round((tx.matchConfidence ?? 1) * 100)})
                      </span>
                    )}
                  </td>
                  <td>
                    {(tx.status === 'Discrepancy' || tx.status === 'Unmatched') && summary.unmatchedPayments.length > 0 && (
                      <button
                        className="btn btn-secondary btn-sm"
                        onClick={() => {
                          setManualTx(tx);
                          setSelectedPaymentId(tx.matchedPaymentOrderId ?? summary.unmatchedPayments[0].paymentOrderId);
                        }}
                      >
                        <Link2 size={12} /> Çözümle
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {summary.unmatchedPayments.length > 0 && (
        <div className="card">
          <div className="card-header">
            <h3 className="card-title">Banka Hareketi Bekleyen Gerçekleşmiş Ödemeler</h3>
            <span className="badge badge-warning">{summary.unmatchedPayments.length} Bekliyor</span>
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Ödeme Ref</th>
                  <th>Fatura No</th>
                  <th>Alıcı</th>
                  <th className="text-right">Tutar</th>
                  <th>Ödeme Tarihi</th>
                  <th className="text-right">Geçen Süre</th>
                </tr>
              </thead>
              <tbody>
                {summary.unmatchedPayments.map((p) => (
                  <tr key={p.paymentOrderId}>
                    <td className="mono" style={{ fontWeight: 600 }}>{p.paymentReference}</td>
                    <td className="mono">{p.invoiceNumber}</td>
                    <td>{p.beneficiaryName}</td>
                    <td className="text-right mono" style={{ fontWeight: 700 }}>{formatMoney(p.amount, p.currency)}</td>
                    <td>{formatDate(p.executedAtUtc)}</td>
                    <td className="text-right mono">{p.daysSinceExecution} gün</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {showImport && (
        <div className="modal-backdrop" onClick={() => setShowImport(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 12px' }}>Banka Ekstresi İçe Aktar (CSV)</h3>
            <form onSubmit={handleImportCsv}>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Banka Hesap Adı</label>
                <input value={bankName} onChange={(e) => setBankName(e.target.value)} required />
              </div>
              <div className="form-field" style={{ marginBottom: 14 }}>
                <label>CSV Satırları (ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference)</label>
                <textarea
                  rows={7}
                  className="mono"
                  value={csvContent}
                  onChange={(e) => setCsvContent(e.target.value)}
                  required
                />
              </div>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowImport(false)}>Vazgeç</button>
                <button type="submit" className="btn btn-primary">İçe Aktar ve Eşleştir</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {manualTx && (
        <div className="modal-backdrop" onClick={() => setManualTx(null)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 12px' }}>Uyuşmazlık Çözümle — {manualTx.externalTransactionId}</h3>
            <p style={{ fontSize: 13, color: '#64748b' }}>
              Banka Çıkışı: <strong className="mono">{formatMoney(manualTx.amount, manualTx.currency)}</strong> ({manualTx.counterpartyName})
            </p>
            <form onSubmit={handleManualMatch}>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Eşleştirilecek Ödeme Talimatı</label>
                <select value={selectedPaymentId} onChange={(e) => setSelectedPaymentId(e.target.value)} required>
                  {summary.unmatchedPayments.map((p) => (
                    <option key={p.paymentOrderId} value={p.paymentOrderId}>
                      {p.paymentReference} — {p.beneficiaryName} ({formatMoney(p.amount, p.currency)})
                    </option>
                  ))}
                </select>
              </div>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Mutabakat Notu</label>
                <input value={manualNotes} onChange={(e) => setManualNotes(e.target.value)} required />
              </div>
              <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13, marginBottom: 16 }}>
                <input
                  type="checkbox"
                  checked={postVarianceFee}
                  onChange={(e) => setPostVarianceFee(e.target.checked)}
                />
                Pozitif tutar farkını otomatik Banka Masrafı olarak kaydet (Borç 6500 / Alacak 1020)
              </label>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setManualTx(null)}>Vazgeç</button>
                <button type="submit" className="btn btn-primary">Manuel Eşleştirmeyi Onayla</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
