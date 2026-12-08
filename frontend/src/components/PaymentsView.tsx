import { useEffect, useState } from 'react';
import { CreditCard, Play, RotateCcw, FileDown, Repeat } from 'lucide-react';
import { api, ApiError, downloadPdf, formatDateTime, formatMoney, trMethod, trStatus } from '../api';
import type { Invoice, PaymentOrder } from '../types';

export function PaymentsView() {
  const [payments, setPayments] = useState<PaymentOrder[]>([]);
  const [approvedInvoices, setApprovedInvoices] = useState<Invoice[]>([]);
  const [selectedInvoiceId, setSelectedInvoiceId] = useState('');
  const [method, setMethod] = useState('Eft');
  const [executeImmediately, setExecuteImmediately] = useState(true);
  const [idempotencyKey, setIdempotencyKey] = useState(() => `odeme-key-${Date.now()}`);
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
          ? `IDEMPOTENT TEKRAR (X-Idempotency-Replayed: true) — Çift ödeme yapılmadan mevcut ${payment.paymentReference} kaydı döndürüldü!`
          : `${payment.paymentReference} ödeme talimatı oluşturuldu (${trStatus(payment.status)}). Çift taraflı muhasebe kaydı işlendi!`,
      });
      setIdempotencyKey(`odeme-key-${Date.now()}`);
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ödeme talimatı oluşturulamadı.' });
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
        text: `Idempotency Doğrulandı! X-Idempotency-Replayed=${replayed} | Anahtar: '${lastSubmitted.key}' -> Çift tahsilat olmadan mevcut ${payment.paymentReference} döndürüldü.`,
      });
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Tekrar testi başarısız oldu.' });
    }
  }

  async function handleExecute(p: PaymentOrder) {
    setFeedback(null);
    try {
      const updated = await api.executePayment(p.id, p.version);
      setFeedback({
        type: 'success',
        text: `${updated.paymentReference} ödemesi gerçekleştirildi! (Borç 2000 Satıcılar / Alacak 1020 Banka yevmiye kaydı kesildi.)`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ödeme yürütülemedi.' });
    }
  }

  async function handleReverse(p: PaymentOrder) {
    const reason = window.prompt(`${p.paymentReference} Ödemesi İçin Ters Kayıt\n(Kayıt silinmez, karşı muhasebe fişi kesilir) Gerekçe:`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.reversePayment(p.id, reason, p.version);
      setFeedback({
        type: 'success',
        text: `${p.paymentReference} ödemesi ters muhasebe kaydıyla iptal edildi.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ters kayıt işlemi başarısız oldu.' });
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

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Idempotent Ödeme Talimatı Oluştur</h3>
          {lastSubmitted && (
            <button className="btn btn-secondary btn-sm" onClick={() => void handleReplayTest()}>
              <Repeat size={13} /> Son Anahtarı Tekrar Gönder (Idempotency Testi)
            </button>
          )}
        </div>

        {approvedInvoices.length === 0 ? (
          <div style={{ fontSize: 13, color: '#64748b' }}>
            Şu an ödeme bekleyen onaylanmış fatura yok. Önce <strong>Onay Süreçleri</strong> sekmesinden bir faturayı onaylayın.
          </div>
        ) : (
          <form onSubmit={handleCreatePayment}>
            <div className="form-grid" style={{ marginBottom: 14 }}>
              <div className="form-field">
                <label>Onaylı Fatura</label>
                <select value={selectedInvoiceId} onChange={(e) => setSelectedInvoiceId(e.target.value)} required>
                  {approvedInvoices.map((inv) => (
                    <option key={inv.id} value={inv.id}>
                      {inv.invoiceNumber} — {inv.vendorName} ({formatMoney(inv.totalAmount, inv.currency)})
                    </option>
                  ))}
                </select>
              </div>
              <div className="form-field">
                <label>Ödeme Yöntemi</label>
                <select value={method} onChange={(e) => setMethod(e.target.value)}>
                  <option value="Eft">EFT</option>
                  <option value="Fast">FAST Anlık Transfer</option>
                  <option value="WireTransfer">Havale</option>
                  <option value="Swift">SWIFT</option>
                </select>
              </div>
              <div className="form-field">
                <label>Idempotency-Key (Benzersiz İstek Anahtarı)</label>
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
                  Ödemeyi Hemen Gerçekleştir ve Muhasebe Fişini Kes
                </label>
              </div>
            </div>
            <button type="submit" className="btn btn-primary">
              <CreditCard size={15} /> Ödeme Talimatı Oluştur
            </button>
          </form>
        )}
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Ödeme Talimatları Listesi</h3>
          <span className="badge badge-info">Toplam {payments.length} Talimat</span>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Referans ve Idempotency Anahtarı</th>
                <th>Fatura ve Alıcı</th>
                <th className="text-right">Tutar</th>
                <th>Yöntem</th>
                <th>Durum</th>
                <th>Mutabakat</th>
                <th>İşlemler</th>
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
                  <td>{trMethod(p.method)}</td>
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
                      {trStatus(p.status)}
                    </span>
                    {p.executedAtUtc && (
                      <div style={{ fontSize: 11, color: '#64748b', marginTop: 2 }}>{formatDateTime(p.executedAtUtc)}</div>
                    )}
                  </td>
                  <td>
                    <span className={`badge ${p.isReconciled ? 'badge-success' : 'badge-neutral'}`}>
                      {p.isReconciled ? 'Mutabık' : 'Banka Bekliyor'}
                    </span>
                  </td>
                  <td>
                    <div className="actions-row">
                      {p.status === 'Authorized' && (
                        <button className="btn btn-success btn-sm" onClick={() => void handleExecute(p)}>
                          <Play size={12} /> Yürüt
                        </button>
                      )}
                      {p.status === 'Executed' && (
                        <button className="btn btn-secondary btn-sm" onClick={() => void handleReverse(p)}>
                          <RotateCcw size={12} /> Ters Kayıt
                        </button>
                      )}
                      <button
                        className="btn btn-secondary btn-sm"
                        onClick={() => void downloadPdf(`/api/reports/payments/${p.id}/voucher.pdf`, `Dekont-${p.paymentReference}.pdf`)}
                        title="Ödeme Dekontu PDF İndir"
                      >
                        <FileDown size={12} /> Dekont PDF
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
