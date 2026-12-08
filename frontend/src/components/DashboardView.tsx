import { useEffect, useState } from 'react';
import { FileDown, RefreshCw, AlertTriangle, CheckCircle2, Layers } from 'lucide-react';
import { api, downloadPdf, formatMoney } from '../api';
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

  if (loading && !data) return <div className="card">Loading financial telemetry (Dapper read model)...</div>;
  if (error) return <div className="alert alert-error">{error}</div>;
  if (!data) return null;

  const maxVendorSpend = Math.max(...data.spendByVendor.map((v) => v.totalAmount), 1);

  return (
    <div>
      <div className="card-header" style={{ marginBottom: 16 }}>
        <div style={{ fontSize: 13, color: '#64748b' }}>
          Real-time Dapper SQL financial read model • Base Currency: <strong>{data.baseCurrency}</strong>
        </div>
        <div className="actions-row">
          <button
            className="btn btn-secondary btn-sm"
            onClick={() => void downloadPdf('/api/reports/trial-balance.pdf', 'LedgerFlow-TrialBalance.pdf')}
          >
            <FileDown size={14} /> Trial Balance PDF
          </button>
          <button
            className="btn btn-secondary btn-sm"
            onClick={() => void downloadPdf('/api/reports/reconciliation.pdf', 'LedgerFlow-Reconciliation.pdf')}
          >
            <FileDown size={14} /> Discrepancy Report PDF
          </button>
          <button className="btn btn-primary btn-sm" onClick={() => void load()}>
            <RefreshCw size={14} /> Refresh
          </button>
        </div>
      </div>

      <div className="grid-4">
        <div className="kpi-card">
          <div className="kpi-label">Cash &amp; Bank Balance (1020)</div>
          <div className="kpi-value mono">{formatMoney(data.cashAndBankBalance, data.baseCurrency)}</div>
          <div className="kpi-foot">Real-time Double-Entry Asset Balance</div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Accounts Payable (2000)</div>
          <div className="kpi-value mono">{formatMoney(data.accountsPayableBalance, data.baseCurrency)}</div>
          <div className="kpi-foot">
            {data.approvedUnpaidCount} approved invoice(s) awaiting payment
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Pending Approvals</div>
          <div className="kpi-value mono">{formatMoney(data.pendingApprovalAmount, data.baseCurrency)}</div>
          <div className="kpi-foot">
            {data.pendingApprovalCount} workflow(s) in multi-stage review
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-label">Bank Reconciliation Rate</div>
          <div className="kpi-value mono" style={{ color: data.discrepancyCount > 0 ? '#b45309' : '#047857' }}>
            {data.reconciliationRatePercent.toFixed(1)}%
          </div>
          <div className="kpi-foot">
            {data.matchedBankTransactions} matched • {data.discrepancyCount} open discrepanc{data.discrepancyCount === 1 ? 'y' : 'ies'}
          </div>
        </div>
      </div>

      <div className="grid-2">
        <div className="card">
          <div className="card-header">
            <h3 className="card-title">Accounts Payable Aging Analysis</h3>
            {data.overdueInvoicesCount > 0 ? (
              <span className="badge badge-danger">
                <AlertTriangle size={12} /> {data.overdueInvoicesCount} Overdue
              </span>
            ) : (
              <span className="badge badge-success">
                <CheckCircle2 size={12} /> No Overdue Payables
              </span>
            )}
          </div>
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Aging Bucket</th>
                  <th className="text-right">Invoices</th>
                  <th className="text-right">Open Exposure</th>
                </tr>
              </thead>
              <tbody>
                {data.payablesAging.map((b) => (
                  <tr key={b.bucket}>
                    <td style={{ fontWeight: 500 }}>{b.bucket}</td>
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
            <h3 className="card-title">Spend Concentration by Vendor</h3>
            <span className="badge badge-info">{data.totalInvoices} Total Invoices</span>
          </div>
          {data.spendByVendor.map((v) => (
            <div className="bar-row" key={v.vendorName}>
              <div className="bar-label">
                <span style={{ fontWeight: 500 }}>
                  {v.vendorName} <span style={{ color: '#64748b' }}>({v.invoiceCount})</span>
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
            <Layers size={16} /> Event-Driven Transactional Outbox &amp; Treasury Health
          </h3>
          <span className="badge badge-success">Modular Monolith Active</span>
        </div>
        <div className="grid-4" style={{ marginBottom: 0 }}>
          <div>
            <div className="kpi-label">Total Settled Outflows</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {formatMoney(data.totalPaidAmount, data.baseCurrency)}
            </div>
            <div className="kpi-foot">{data.paidInvoicesCount} paid invoice(s)</div>
          </div>
          <div>
            <div className="kpi-label">Total Booked Expenses</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {formatMoney(data.totalExpenseBalance, data.baseCurrency)}
            </div>
            <div className="kpi-foot">Accounts 6000 + 6100</div>
          </div>
          <div>
            <div className="kpi-label">Outbox Dispatched</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4, color: '#047857' }}>
              {data.processedOutboxCount}
            </div>
            <div className="kpi-foot">Delivered via RabbitMQ / Bus</div>
          </div>
          <div>
            <div className="kpi-label">Outbox Pending</div>
            <div className="mono" style={{ fontSize: 18, fontWeight: 700, marginTop: 4 }}>
              {data.pendingOutboxCount}
            </div>
            <div className="kpi-foot">Drained automatically every 5s</div>
          </div>
        </div>
      </div>
    </div>
  );
}
