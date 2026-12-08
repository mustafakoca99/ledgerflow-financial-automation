import { useEffect, useState } from 'react';
import { Plus, Send, RotateCcw, Search } from 'lucide-react';
import { api, ApiError, formatDate, formatMoney, trStatus } from '../api';
import type { Invoice } from '../types';

function statusBadge(status: string) {
  switch (status) {
    case 'Paid':
      return 'badge-success';
    case 'Approved':
      return 'badge-info';
    case 'PendingApproval':
    case 'ScheduledForPayment':
      return 'badge-warning';
    case 'Rejected':
    case 'Reversed':
      return 'badge-danger';
    default:
      return 'badge-neutral';
  }
}

export function InvoicesView() {
  const [invoices, setInvoices] = useState<Invoice[]>([]);
  const [statusFilter, setStatusFilter] = useState('');
  const [search, setSearch] = useState('');
  const [feedback, setFeedback] = useState<{ type: 'success' | 'error'; text: string } | null>(null);
  const [showCreate, setShowCreate] = useState(false);

  // Yeni fatura formu
  const [invoiceNumber, setInvoiceNumber] = useState(`FAT-2026-${Math.floor(2000 + Math.random() * 7000)}`);
  const [vendorName, setVendorName] = useState('Tedarikçi F');
  const [vendorTaxId, setVendorTaxId] = useState('1000000006');
  const [vendorIban, setVendorIban] = useState('TR330006100519786457841326');
  const [currency, setCurrency] = useState('TRY');
  const [dueDate, setDueDate] = useState(() => new Date(Date.now() + 14 * 86400000).toISOString().slice(0, 10));
  const [notes, setNotes] = useState('Aylık sunucu ve altyapı hizmeti');
  const [lineDesc, setLineDesc] = useState('Yönetilen Altyapı Hizmeti');
  const [qty, setQty] = useState('1');
  const [unitPrice, setUnitPrice] = useState('18500');
  const [taxRate, setTaxRate] = useState('20');

  async function load() {
    try {
      setInvoices(await api.invoices(statusFilter || undefined, search || undefined));
    } catch (e) {
      setFeedback({ type: 'error', text: (e as Error).message });
    }
  }

  useEffect(() => {
    void load();
  }, [statusFilter]);

  async function handleCreate(e: React.FormEvent) {
    e.preventDefault();
    setFeedback(null);
    try {
      const created = await api.createInvoice({
        invoiceNumber,
        vendorName,
        vendorTaxId,
        vendorIban,
        currency,
        issueDateUtc: new Date().toISOString(),
        dueDateUtc: new Date(`${dueDate}T00:00:00Z`).toISOString(),
        notes,
        lines: [
          {
            description: lineDesc,
            quantity: Number(qty),
            unitPrice: Number(unitPrice),
            taxRatePercent: Number(taxRate),
            expenseAccountCode: '6100',
          },
        ],
      });
      setShowCreate(false);
      setInvoiceNumber(`FAT-2026-${Math.floor(2000 + Math.random() * 7000)}`);
      setFeedback({ type: 'success', text: `${created.invoiceNumber} numaralı fatura oluşturuldu (MOD-97 IBAN ve tutar kontrolü doğrulandı).` });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Fatura oluşturulamadı.' });
    }
  }

  async function handleSubmit(inv: Invoice) {
    setFeedback(null);
    try {
      const updated = await api.submitInvoice(inv.id, inv.version);
      setFeedback({
        type: 'success',
        text: `${updated.invoiceNumber} numaralı fatura çok aşamalı onay sürecine gönderildi.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Onaya gönderme başarısız oldu.' });
    }
  }

  async function handleReverse(inv: Invoice) {
    const reason = window.prompt(`${inv.invoiceNumber} için Ters Kayıt\nDenetim gerekçesi girin (finansal kayıtlar asla silinmez):`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.reverseInvoice(inv.id, reason, inv.version);
      setFeedback({
        type: 'success',
        text: `${inv.invoiceNumber} numaralı fatura karşı çift taraflı ters yevmiye kaydıyla iptal edildi.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ters kayıt işlemi başarısız oldu.' });
    }
  }

  const previewNet = Number(qty || 0) * Number(unitPrice || 0);
  const previewTax = previewNet * (Number(taxRate || 0) / 100);

  return (
    <div>
      {feedback && (
        <div className={`alert ${feedback.type === 'success' ? 'alert-success' : 'alert-error'}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Kapat</button>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              <input
                placeholder="Fatura no veya tedarikçi ara..."
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && void load()}
                style={{ padding: '7px 10px', borderRadius: 7, border: '1px solid #e2e8f0', fontSize: 13 }}
              />
              <button className="btn btn-secondary btn-sm" onClick={() => void load()}>
                <Search size={14} />
              </button>
            </div>
            <select
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              style={{ padding: '7px 10px', borderRadius: 7, border: '1px solid #e2e8f0', fontSize: 13 }}
            >
              <option value="">Tüm Durumlar</option>
              <option value="Draft">Taslak</option>
              <option value="PendingApproval">Onay Bekliyor</option>
              <option value="Approved">Onaylandı</option>
              <option value="ScheduledForPayment">Ödeme Planlandı</option>
              <option value="Paid">Ödendi</option>
              <option value="Rejected">Reddedildi</option>
              <option value="Reversed">Ters Kayıt</option>
            </select>
          </div>
          <button className="btn btn-primary" onClick={() => setShowCreate(true)}>
            <Plus size={15} /> Yeni Fatura
          </button>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Fatura No</th>
                <th>Tedarikçi ve IBAN</th>
                <th>Vade Tarihi</th>
                <th className="text-right">Net Tutar</th>
                <th className="text-right">KDV</th>
                <th className="text-right">Genel Toplam</th>
                <th>Durum</th>
                <th>İşlemler</th>
              </tr>
            </thead>
            <tbody>
              {invoices.map((inv) => (
                <tr key={inv.id}>
                  <td>
                    <div className="mono" style={{ fontWeight: 600 }}>{inv.invoiceNumber}</div>
                    <div style={{ fontSize: 11, color: '#64748b' }}>Sürüm v{inv.version}</div>
                  </td>
                  <td>
                    <div style={{ fontWeight: 600 }}>{inv.vendorName}</div>
                    <div className="mono" style={{ fontSize: 11, color: '#64748b' }}>{inv.vendorIban}</div>
                  </td>
                  <td>
                    <div>{formatDate(inv.dueDateUtc)}</div>
                    {inv.isOverdue && <span className="badge badge-danger" style={{ marginTop: 3 }}>Vadesi Geçmiş</span>}
                  </td>
                  <td className="text-right mono">{formatMoney(inv.netAmount, inv.currency)}</td>
                  <td className="text-right mono">{formatMoney(inv.taxAmount, inv.currency)}</td>
                  <td className="text-right mono" style={{ fontWeight: 700 }}>
                    {formatMoney(inv.totalAmount, inv.currency)}
                  </td>
                  <td>
                    <span className={`badge ${statusBadge(inv.status)}`}>{trStatus(inv.status)}</span>
                    {inv.reversalReason && (
                      <div style={{ fontSize: 11, color: '#b91c1c', marginTop: 3 }}>Ters Kayıt: {inv.reversalReason}</div>
                    )}
                  </td>
                  <td>
                    <div className="actions-row">
                      {inv.status === 'Draft' && (
                        <button className="btn btn-primary btn-sm" onClick={() => void handleSubmit(inv)}>
                          <Send size={12} /> Onaya Gönder
                        </button>
                      )}
                      {(inv.status === 'Approved' || inv.status === 'Paid') && (
                        <button className="btn btn-secondary btn-sm" onClick={() => void handleReverse(inv)}>
                          <RotateCcw size={12} /> Ters Kayıt
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {showCreate && (
        <div className="modal-backdrop" onClick={() => setShowCreate(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 14px' }}>Yeni Tedarikçi Faturası Oluştur</h3>
            <form onSubmit={handleCreate}>
              <div className="form-grid" style={{ marginBottom: 14 }}>
                <div className="form-field">
                  <label>Fatura Numarası</label>
                  <input value={invoiceNumber} onChange={(e) => setInvoiceNumber(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Tedarikçi Adı</label>
                  <input value={vendorName} onChange={(e) => setVendorName(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Vergi Numarası</label>
                  <input value={vendorTaxId} onChange={(e) => setVendorTaxId(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Tedarikçi IBAN (ISO-7064 MOD-97 Doğrulamalı)</label>
                  <input className="mono" value={vendorIban} onChange={(e) => setVendorIban(e.target.value)} required />
                </div>
                <div className="form-field">
                  <label>Para Birimi</label>
                  <select value={currency} onChange={(e) => setCurrency(e.target.value)}>
                    <option value="TRY">TRY</option>
                    <option value="USD">USD</option>
                    <option value="EUR">EUR</option>
                    <option value="GBP">GBP</option>
                  </select>
                </div>
                <div className="form-field">
                  <label>Vade Tarihi</label>
                  <input type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} required />
                </div>
              </div>

              <div style={{ padding: 12, background: '#f8fafc', borderRadius: 8, border: '1px solid #e2e8f0', marginBottom: 14 }}>
                <div style={{ fontSize: 12, fontWeight: 700, marginBottom: 10 }}>Fatura Kalemi (Decimal Hassasiyet)</div>
                <div className="form-grid">
                  <div className="form-field" style={{ gridColumn: '1 / -1' }}>
                    <label>Açıklama</label>
                    <input value={lineDesc} onChange={(e) => setLineDesc(e.target.value)} required />
                  </div>
                  <div className="form-field">
                    <label>Miktar</label>
                    <input type="number" step="0.01" value={qty} onChange={(e) => setQty(e.target.value)} required />
                  </div>
                  <div className="form-field">
                    <label>Birim Fiyat</label>
                    <input type="number" step="0.01" value={unitPrice} onChange={(e) => setUnitPrice(e.target.value)} required />
                  </div>
                  <div className="form-field">
                    <label>KDV Oranı (%)</label>
                    <input type="number" step="0.5" value={taxRate} onChange={(e) => setTaxRate(e.target.value)} required />
                  </div>
                  <div className="form-field">
                    <label>Hesaplanan Toplam</label>
                    <div className="mono" style={{ padding: '8px 0', fontWeight: 700, fontSize: 15 }}>
                      {formatMoney(previewNet + previewTax, currency)}
                    </div>
                  </div>
                </div>
              </div>

              <div className="form-field" style={{ marginBottom: 16 }}>
                <label>Notlar</label>
                <input value={notes} onChange={(e) => setNotes(e.target.value)} />
              </div>

              <div className="actions-row" style={{ justifyContent: 'flex-end' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowCreate(false)}>
                  Vazgeç
                </button>
                <button type="submit" className="btn btn-primary">
                  Taslak Fatura Oluştur
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
