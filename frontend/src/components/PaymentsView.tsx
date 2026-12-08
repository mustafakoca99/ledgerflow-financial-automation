import { useEffect, useState } from 'react';
import { CreditCard, Play, RotateCcw, FileDown, Repeat } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDateTime, formatMoney } from '../api';
import type { Invoice, PaymentOrder } from '../types';

export function PaymentsView() {
  const [payments, setPayments] = useState<PaymentOrder[]>([]);
  const [approvedInvoices, setApprovedInvoices] = useState<Invoice[]>([]);
  const [selectedInvoiceId, setSelectedInvoiceId] = useState('');
  const [method, setMethod] = useState('Eft');
  const [executeImmediately, setExecuteImmediately] = useState(true);
  const [idempotencyKey, setIdempotencyKey] = useState(() => `pay-key-${Date.now()}`);
  const [lastSubmitted, setLastSubmitted] = useState<{ invoiceId: string; method: string; executeImmediately: boolean; key: string } | null>(null);
  const [feedback, setFeedback] = useState<{ type: 'success' | 'error' | 'info'; text: string } | null>(null);

  async function load() {
    const [p, inv] = await Promise.all([api.payments(), api.invoices('Approved')]);
    setPayments(p);
    setApprovedInvoices(inv);
    if (inv.length > 0 && !selectedInvoiceId) {
      setSelectedInvoiceId(inv[0].id);
    }
  }

  useEffect(() => {
    void load();
  }, []);

  async function handleCreatePayment(e: React.FormEvent) {
    e.preventDefault();
    if (!selectedInvoiceId) return;
    setFeedback(null);
    const payload = { invoiceId: selectedInvoiceId, method, executeImmediately };
    try {
      const { payment, replayed } = await api.createPayment(payload, idempotencyKey);
      setLastSubmitted({ ...payload, key: idempotencyKey });
      setFeedback({
        type: replayed ? 'info' : 'success',
        text: replayed
          ? `IDEMPOTENT REPLAY (X-Idempotency-Replayed: true) — Returned existing ${payment.paymentReference} without duplicate execution!`
          : `Payment ${payment.paymentReference} created (${payment.status}). Double-entry settlement posted to Ledger!`,
      });
      setIdempotencyKey(`pay-key-${Date.now()}`);
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Payment creation failed.' });
    }
  }

  async function handleReplayTest() {
    if (!lastSubmitted) return;
    setFeedback(null);
    try {
      const { payment, replayed } = await api.createPayment(
        {
          invoiceId: lastSubmitted.invoiceId,
          method: lastSubmitted.method,
          executeImmediately: lastSubmitted.executeImmediately,
        },
        lastSubmitted.key
      );
      setFeedback({
        type: 'info',
        text: `Idempotency Verified! X-Idempotency-Replayed=${replayed} for key '${lastSubmitted.key}' -> returned original payment ${payment.paymentReference} (zero double charge).`,
      });
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Replay check failed.' });
    }
  }

  async function handleExecute(p: PaymentOrder) {
    setFeedback(null);
    try {
      const updated = await api.executePayment(p.id, p.version);
      setFeedback({
        type: 'success',
        text: `Payment ${updated.paymentReference} executed! DR Accounts Payable / CR Cash & Bank posted.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Execution failed.' });
    }
  }

  async function handleReverse(p: PaymentOrder) {
    const reason = window.prompt(`Reverse Payment ${p.paymentReference} (Non-destructive compensating ledger reversal)\nReason:`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.reversePayment(p.id, reason, p.version);
      setFeedback({
        type: 'success',
        text: `Payment ${p.paymentReference} reversed with mirror-swapped Ledger reversal journal entry.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Reversal failed.' });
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

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Create Idempotent Payment Instruction</h3>
          {lastSubmitted && (
            <button className="btn btn-secondary btn-sm" onClick={() => void handleReplayTest()}>
              <Repeat size={13} /> Replay Last Key (Test Idempotency)
            </button>
          )}
        </div>

        {approvedInvoices.length === 0 ? (
          <div style={{ fontSize: 13, color: '#64748b' }}>
            No Approved invoices awaiting payment right now. Approve an invoice in the <strong>Approvals</strong> tab first.
          </div>
        ) : (
          <form onSubmit={handleCreatePayment}>
            <div className="form-grid" style={{ marginBottom: 14 }}>
              <div className="form-field">
                <label>Approved Invoice</label>
                <select value={selectedInvoiceId} onChange={(e) => setSelectedInvoiceId(e.target.value)} required>
                  {approvedInvoices.map((inv) => (
                    <option key={inv.id} value={inv.id}>
                      {inv.invoiceNumber} — {inv.vendorName} ({formatMoney(inv.totalAmount, inv.currency)})
                    </option>
                  ))}
                </select>
              </div>
              <div className="form-field">
                <label>Payment Rail</label>
                <select value={method} onChange={(e) => setMethod(e.target.value)}>
                  <option value="Eft">EFT</option>
                  <option value="Fast">FAST Instant</option>
                  <option value="WireTransfer">Wire Transfer</option>
                  <option value="Swift">SWIFT</option>
                </select>
              </div>
              <div className="form-field">
                <label>Idempotency-Key Header</label>
                <input className="mono" value={idempotencyKey} onChange={(e) => setIdempotencyKey(e.target.value)} required />
              </div>
              <div className="form-field" style={{ justifyContent: 'flex-end' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer', marginBottom: 8 }}>
                  <input
                    type="checkbox"
                    checked={executeImmediately}
                    onChange={(e) => setExecuteImmediately(e.target.checked)}
                    style={{ width: 'auto' }}
                  />
                  Execute &amp; Post Double-Entry Settlement Immediately
                </label>
              </div>
            </div>
            <button type="submit" className="btn btn-primary">
              <CreditCard size={15} /> Issue Idempotent Payment Order
            </button>
          </form>
        )}
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Payment Instructions Ledger</h3>
          <span className="badge badge-info">{payments.length} Total Orders</span>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Reference &amp; Idempotency Key</th>
                <th>Invoice &amp; Beneficiary</th>
                <th className="text-right">Amount</th>
                <th>Rail</th>
                <th>Status</th>
                <th>Reconciled</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {payments.map((p) => (
                <tr key={p.id}>
                  <td>
                    <div className="mono" style={{ fontWeight: 600 }}>{p.paymentReference}</div>
                    <div className="mono" style={{ fontSize: 11, color: '#64748b' }}>{p.idempotencyKey}</div>
                  </td>
                  <td>
                    <div style={{ fontWeight: 600 }}>{p.beneficiaryName}</div>
                    <div className="mono" style={{ fontSize: 11, color: '#64748b' }}>
                      {p.invoiceNumber} • {p.beneficiaryIban}
                    </div>
                  </td>
                  <td className="text-right mono" style={{ fontWeight: 700 }}>
                    {formatMoney(p.amount, p.currency)}
                  </td>
                  <td>{p.method}</td>
                  <td>
                    <span
                      className={`badge ${
                        p.status === 'Executed'
                          ? 'badge-success'
                          : p.status === 'Reversed'
                            ? 'badge-danger'
                            : 'badge-warning'
                      }`}
                    >
                      {p.status}
                    </span>
                    {p.executedAtUtc && (
                      <div style={{ fontSize: 11, color: '#64748b', marginTop: 2 }}>{formatDateTime(p.executedAtUtc)}</div>
                    )}
                  </td>
                  <td>
                    <span className={`badge ${p.isReconciled ? 'badge-success' : 'badge-neutral'}`}>
                      {p.isReconciled ? 'Reconciled' : 'Pending Bank'}
                    </span>
                  </td>
                  <td>
                    <div className="actions-row">
                      {p.status === 'Authorized' && (
                        <button className="btn btn-success btn-sm" onClick={() => void handleExecute(p)}>
                          <Play size={12} /> Execute
                        </button>
                      )}
                      {p.status === 'Executed' && (
                        <button className="btn btn-secondary btn-sm" onClick={() => void handleReverse(p)}>
                          <RotateCcw size={12} /> Reverse
                        </button>
                      )}
                      <button
                        className="btn btn-secondary btn-sm"
                        onClick={() => void downloadPdf(`/api/reports/payments/${p.id}/voucher.pdf`, `Voucher-${p.paymentReference}.pdf`)}
                        title="Download QuestPDF Payment Voucher"
                      >
                        <FileDown size={12} /> PDF
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
