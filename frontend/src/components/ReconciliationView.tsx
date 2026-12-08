import { useEffect, useState } from 'react';
import { Upload, Play, Link2, FileDown, AlertTriangle } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDate, formatMoney } from '../api';
import type { BankTransaction, ReconciliationSummary } from '../types';

const SAMPLE_CSV = `ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference
BNK-TX-9910,${new Date().toISOString().slice(0, 10)},24000.00,TRY,Debit,Apex ERP Consulting A.S.,TR330006100519786457841326,EFT INV-2026-1004 SETTLEMENT
BNK-TX-9911,${new Date().toISOString().slice(0, 10)},1850.00,TRY,Debit,Unrecognized Wire Fee,TR330006100519786457841326,MISC BANK CHARGE`;

export function ReconciliationView() {
  const [summary, setSummary] = useState<ReconciliationSummary | null>(null);
  const [showImport, setShowImport] = useState(false);
  const [csvContent, setCsvContent] = useState(SAMPLE_CSV);
  const [bankName, setBankName] = useState('Garanti BBVA Corporate');
  const [manualTx, setManualTx] = useState<BankTransaction | null>(null);
  const [selectedPaymentId, setSelectedPaymentId] = useState('');
  const [postVarianceFee, setPostVarianceFee] = useState(true);
  const [manualNotes, setManualNotes] = useState('Approved wire transfer fee variance');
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
        fileName: `statement_${Date.now()}.csv`,
        bankName,
        accountIban: 'TR330006100519786457841326',
        csvContent,
        runMatchingImmediately: true,
      });
      setShowImport(false);
      setFeedback({ type: 'success', text: 'Bank statement imported and Reconciliation Matching Engine executed!' });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Import failed.' });
    }
  }

  async function handleRunEngine() {
    setFeedback(null);
    try {
      const updated = await api.runMatching();
      setSummary(updated);
      setFeedback({ type: 'success', text: `Matching engine completed. Match rate: ${updated.matchRatePercent}%.` });
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Matching failed.' });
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
        text: 'Manual reconciliation completed! Any positive variance was booked automatically to Account 6500 (Bank Fee Expense).',
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Manual match failed.' });
    }
  }

  if (!summary) return <div className="card">Loading Reconciliation Engine...</div>;

  return (
    <div>
      {feedback && (
        <div className={`alert alert-${feedback.type}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Dismiss</button>
        </div>
      )}

      <div className="grid-4">
        <div className="kpi-card">
          <div className="kpi-label">Match Rate</div>
          <div className="kpi-value mono">{summary.matchRatePercent.toFixed(1)}%</div>
          <div className="kpi-foot">{summary.autoMatchedCount} auto • {summary.manualMatchedCount} manual</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Matched Volume</div>
          <div className="kpi-value mono">{formatMoney(summary.totalMatchedAmount)}</div>
          <div className="kpi-foot">{summary.matches.length} reconciled payment(s)</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Bank Discrepancies</div>
          <div className="kpi-value mono" style={{ color: summary.discrepancyCount > 0 ? '#b91c1c' : '#047857' }}>
            {summary.discrepancyCount}
          </div>
          <div className="kpi-foot">Variance exposure: {formatMoney(summary.totalDiscrepancyVariance)}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Unmatched Payments</div>
          <div className="kpi-value mono">{summary.unmatchedPaymentsCount}</div>
          <div className="kpi-foot">Executed in LedgerFlow, pending bank feed</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Bank Statement Transactions &amp; Discrepancy Analysis</h3>
          <div className="actions-row">
            <button className="btn btn-secondary btn-sm" onClick={() => setShowImport(true)}>
              <Upload size={13} /> Import CSV Statement
            </button>
            <button className="btn btn-primary btn-sm" onClick={() => void handleRunEngine()}>
              <Play size={13} /> Run Matching Engine
            </button>
            <button
              className="btn btn-secondary btn-sm"
              onClick={() => void downloadPdf('/api/reports/reconciliation.pdf', 'LedgerFlow-Reconciliation.pdf')}
            >
              <FileDown size={13} /> Export PDF
            </button>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Bank Tx ID</th>
                <th>Date</th>
                <th>Counterparty &amp; Reference</th>
                <th className="text-right">Amount</th>
                <th>Status</th>
                <th>Match Strategy / Discrepancy Detail</th>
                <th>Action</th>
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
                      {tx.status}
                    </span>
                  </td>
                  <td style={{ fontSize: 12, maxWidth: 340 }}>
                    {tx.discrepancyType ? (
                      <div style={{ color: '#b91c1c' }}>
                        <strong><AlertTriangle size={12} style={{ verticalAlign: 'middle' }} /> {tx.discrepancyType}:</strong>{' '}
                        {tx.discrepancyDetails}
                      </div>
                    ) : (
                      <span className="mono">
                        {tx.matchStrategy} ({Math.round((tx.matchConfidence ?? 1) * 100)}%)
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
                        <Link2 size={12} /> Resolve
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
            <h3 className="card-title">Executed Payments Awaiting Bank Confirmation</h3>
            <span className="badge badge-warning">{summary.unmatchedPayments.length} Pending Clearing</span>
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Payment Ref</th>
                  <th>Invoice #</th>
                  <th>Beneficiary</th>
                  <th className="text-right">Amount</th>
                  <th>Executed Date</th>
                  <th className="text-right">Age</th>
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
                    <td className="text-right mono">{p.daysSinceExecution}d</td>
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
            <h3 style={{ margin: '0 0 12px' }}>Import Bank Statement (CSV Feed)</h3>
            <form onSubmit={handleImportCsv}>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Bank Name</label>
                <input value={bankName} onChange={(e) => setBankName(e.target.value)} required />
              </div>
              <div className="form-field" style={{ marginBottom: 14 }}>
                <label>CSV Rows (ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference)</label>
                <textarea
                  rows={7}
                  className="mono"
                  value={csvContent}
                  onChange={(e) => setCsvContent(e.target.value)}
                  required
                />
              </div>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowImport(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Import &amp; Auto-Match</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {manualTx && (
        <div className="modal-backdrop" onClick={() => setManualTx(null)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 12px' }}>Resolve Discrepancy — {manualTx.externalTransactionId}</h3>
            <p style={{ fontSize: 13, color: '#64748b' }}>
              Bank Debit: <strong className="mono">{formatMoney(manualTx.amount, manualTx.currency)}</strong> ({manualTx.counterpartyName})
            </p>
            <form onSubmit={handleManualMatch}>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Match to Executed Payment</label>
                <select value={selectedPaymentId} onChange={(e) => setSelectedPaymentId(e.target.value)} required>
                  {summary.unmatchedPayments.map((p) => (
                    <option key={p.paymentOrderId} value={p.paymentOrderId}>
                      {p.paymentReference} — {p.beneficiaryName} ({formatMoney(p.amount, p.currency)})
                    </option>
                  ))}
                </select>
              </div>
              <div className="form-field" style={{ marginBottom: 12 }}>
                <label>Resolution Audit Notes</label>
                <input value={manualNotes} onChange={(e) => setManualNotes(e.target.value)} required />
              </div>
              <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13, marginBottom: 16 }}>
                <input
                  type="checkbox"
                  checked={postVarianceFee}
                  onChange={(e) => setPostVarianceFee(e.target.checked)}
                />
                Automatically post positive variance as Bank Wire Fee (DR 6500 / CR 1020)
              </label>
              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setManualTx(null)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Confirm Manual Match</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
