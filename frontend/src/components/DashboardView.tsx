import { useEffect, useState } from 'react';
import { FileDown, RefreshCw, AlertTriangle, CheckCircle2, Layers } from 'lucide-react';
import { api, downloadPdf, formatMoney, trAging } from '../api';
import type { ExecutiveDashboard } from '../types';

export function DashboardView() {
  const [data, setData] = useState<ExecutiveDashboard | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  async function load() {
    setLoading(true);
    setError(null);
    try {
      setData(await api.dashboard());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    void load();
  }, []);

  if (loading && !data) return <div className="card">Finansal özet verileri yükleniyor...</div>;
  if (error) return <div className="alert alert-error">{error}</div>;
  if (!data) return null;

  const maxVendorSpend = Math.max(...data.spendByVendor.map((v) => v.totalAmount), 1);

  return (
    <div>
      <div className="card-header" style={{ marginBottom: 16 }}>
        <div style={{ fontSize: 13, color: '#64748b' }}>
          Anlık Dapper SQL finansal okuma modeli • Ana Para Birimi: <strong>{data.baseCurrency}</strong>
        </div>
        <div className="actions-row">
          <button
            className="btn btn-secondary btn-sm"
            onClick={() => void downloadPdf('/api/reports/trial-balance.pdf', 'LedgerFlow-Mizan.pdf')}
          >
            <FileDown size={14} /> Mizan PDF
          </button>
          <button
            className="btn btn-secondary btn-sm"
            onClick={() => void downloadPdf('/api/reports/reconciliation.pdf', 'LedgerFlow-Mutabakat-Raporu.pdf')}
          >
            <FileDown size={14} /> Uyuşmazlık Raporu PDF
          </button>
          <button className="btn btn-primary btn-sm" onClick={() => void load()}>
            <RefreshCw size={14} /> Yenile
          </button>
        </div>
      </div>

      <div className="grid-4">
        <div className="kpi-card">
          <div className="kpi-label">Kasa ve Banka Bakiyesi (1020)</div>
          <div className="kpi-value mono">{formatMoney(data.cashAndBankBalance, data.baseCurrency)}</div>
          <div className="kpi-foot">Anlık çift taraflı muhasebe varlık bakiyesi</div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Ödenecek Borçlar / Satıcılar (2000)</div>
          <div className="kpi-value mono">{formatMoney(data.accountsPayableBalance, data.baseCurrency)}</div>
          <div className="kpi-foot">
            Ödeme bekleyen {data.approvedUnpaidCount} onaylı fatura
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Onay Bekleyen Tutar</div>
          <div className="kpi-value mono">{formatMoney(data.pendingApprovalAmount, data.baseCurrency)}</div>
          <div className="kpi-foot">
            Onay sürecinde {data.pendingApprovalCount} aktif akış
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Banka Mutabakat Oranı</div>
          <div className="kpi-value mono" style={{ color: data.discrepancyCount > 0 ? '#b45309' : '#047857' }}>
            %{data.reconciliationRatePercent.toFixed(1)}
          </div>
          <div className="kpi-foot">
            {data.matchedBankTransactions} eşleşti • {data.discrepancyCount} açık uyuşmazlık
          </div>
        </div>
      </div>

      <div className="grid-2">
        <div className="card">
          <div className="card-header">
            <h3 className="card-title">Borç Vade Yaşlandırma Analizi</h3>
            {data.overdueInvoicesCount > 0 ? (
              <span className="badge badge-danger">
                <AlertTriangle size={12} /> {data.overdueInvoicesCount} Gecikmiş
              </span>
            ) : (
              <span className="badge badge-success">
                <CheckCircle2 size={12} /> Gecikmiş Borç Yok
              </span>
            )}
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Vade Dilimi</th>
                  <th className="text-right">Fatura Adedi</th>
                  <th className="text-right">Açık Tutar</th>
                </tr>
              </thead>
              <tbody>
                {data.payablesAging.map((b) => (
                  <tr key={b.bucket}>
                    <td style={{ fontWeight: 500 }}>{trAging(b.bucket)}</td>
                    <td className="text-right mono">{b.invoiceCount}</td>
                    <td className="text-right mono" style={{ fontWeight: 600 }}>
                      {formatMoney(b.totalAmount, data.baseCurrency)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        <div className="card">
          <div className="card-header">
            <h3 className="card-title">Tedarikçi Bazlı Harcama Dağılımı</h3>
            <span className="badge badge-info">Toplam {data.totalInvoices} Fatura</span>
          </div>
          {data.spendByVendor.map((v) => (
            <div className="bar-row" key={v.vendorName}>
              <div className="bar-label">
                <span style={{ fontWeight: 500 }}>
                  {v.vendorName} <span style={{ color: '#64748b' }}>({v.invoiceCount} fatura)</span>
                </span>
                <span className="mono" style={{ fontWeight: 600 }}>
                  {formatMoney(v.totalAmount, data.baseCurrency)}
                </span>
              </div>
              <div className="bar-track">
                <div
                  className="bar-fill"
                  style={{ width: `${Math.max(4, (v.totalAmount / maxVendorSpend) * 100)}%` }}
                />
              </div>
            </div>
          ))}
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Layers size={16} /> Transactional Outbox ve Ödeme Özeti
          </h3>
          <span className="badge badge-success">Sistem Aktif</span>
        </div>
        <div className="grid-4" style={{ marginBottom: 0 }}>
          <div>
            <div className="kpi-label">Toplam Ödenen Tutar</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {formatMoney(data.totalPaidAmount, data.baseCurrency)}
            </div>
            <div className="kpi-foot">{data.paidInvoicesCount} ödenmiş fatura</div>
          </div>
          <div>
            <div className="kpi-label">Toplam Gider Bakiyesi</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {formatMoney(data.totalExpenseBalance, data.baseCurrency)}
            </div>
            <div className="kpi-foot">6000 + 6100 gider hesapları</div>
          </div>
          <div>
            <div className="kpi-label">İletilen Outbox Olayları</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4, color: '#047857' }}>
              {data.processedOutboxCount}
            </div>
            <div className="kpi-foot">RabbitMQ / Olay Hattına iletildi</div>
          </div>
          <div>
            <div className="kpi-label">Bekleyen Outbox Olayları</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {data.pendingOutboxCount}
            </div>
            <div className="kpi-foot">Arka planda 5 sn aralıkla işlenir</div>
          </div>
        </div>
      </div>
    </div>
  );
}
