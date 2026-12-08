import { useEffect, useState } from 'react';
import { Check, X, ShieldAlert } from 'lucide-react';
import { api, ApiError, formatDateTime, formatMoney, trRole, trStatus } from '../api';
import type { ApprovalRule, ApprovalWorkflow, UserProfile } from '../types';

export function ApprovalsView({ user }: { user: UserProfile }) {
  const [workflows, setWorkflows] = useState<ApprovalWorkflow[]>([]);
  const [rules, setRules] = useState<ApprovalRule[]>([]);
  const [feedback, setFeedback] = useState<{ type: 'success' | 'error'; text: string } | null>(null);

  async function load() {
    const [wf, r] = await Promise.all([api.workflows(), api.approvalRules()]);
    setWorkflows(wf);
    setRules(r);
  }

  useEffect(() => {
    void load();
  }, []);

  async function handleApprove(wf: ApprovalWorkflow) {
    const comment = window.prompt(
      `${wf.invoiceNumber} — ${wf.currentStepOrder}. Aşama (${trRole(wf.currentRequiredRole ?? '')}) Onayı:\nOnay notu girin:`,
      'Kontrol edildi ve onaylandı.'
    );
    if (comment === null) return;
    setFeedback(null);
    try {
      const updated = await api.approveWorkflow(wf.id, comment, wf.version);
      setFeedback({
        type: 'success',
        text:
          updated.status === 'Approved'
            ? `Onay süreci tamamlandı! ${wf.invoiceNumber} için çift taraflı AP tahakkuk yevmiye kaydı otomatik oluşturuldu.`
            : `Aşama onaylandı! Sıradaki yetkili role (${trRole(updated.currentRequiredRole ?? '')}) iletildi.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Onay işlemi başarısız oldu.' });
    }
  }

  async function handleReject(wf: ApprovalWorkflow) {
    const reason = window.prompt(`${wf.invoiceNumber} Red İşlemi — Zorunlu ret gerekçesini girin:`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.rejectWorkflow(wf.id, reason, wf.version);
      setFeedback({ type: 'success', text: `${wf.invoiceNumber} onay süreci reddedildi.` });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Ret işlemi başarısız oldu.' });
    }
  }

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
          <h3 className="card-title">Çok Aşamalı Onay Yetki Matrisi</h3>
          <span className="badge badge-info">
            <ShieldAlert size={12} /> Görevler Ayrılığı (SoD) Aktif
          </span>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Onay Politikası</th>
                <th className="text-right">Alt Eşik</th>
                <th className="text-right">Üst Eşik</th>
                <th>Sıralı Onay Zinciri</th>
              </tr>
            </thead>
            <tbody>
              {rules.map((r) => (
                <tr key={r.id}>
                  <td style={{ fontWeight: 600 }}>{r.name}</td>
                  <td className="text-right mono">{formatMoney(r.minAmount)}</td>
                  <td className="text-right mono">{r.maxAmount ? formatMoney(r.maxAmount) : 'Limitsiz'}</td>
                  <td>
                    <div className="stepper">
                      {r.requiredRoles.map((role, idx) => (
                        <span key={role} className="step-node">
                          {idx + 1}. {trRole(role)}
                        </span>
                      ))}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Onay Akışları</h3>
          <span style={{ fontSize: 12, color: '#64748b' }}>
            Aktif Kullanıcı: <strong>{user.fullName}</strong> ({user.roles.map(trRole).join(', ')})
          </span>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Fatura ve Tedarikçi</th>
                <th className="text-right">Tutar</th>
                <th>Uygulanan Kural</th>
                <th>Aşama İlerlemesi</th>
                <th>Durum</th>
                <th>Karar</th>
              </tr>
            </thead>
            <tbody>
              {workflows.map((wf) => (
                <tr key={wf.id}>
                  <td>
                    <div className="mono" style={{ fontWeight: 600 }}>{wf.invoiceNumber}</div>
                    <div style={{ fontSize: 12, color: '#64748b' }}>{wf.vendorName}</div>
                  </td>
                  <td className="text-right mono" style={{ fontWeight: 700 }}>
                    {formatMoney(wf.amount, wf.currency)}
                  </td>
                  <td style={{ fontSize: 12 }}>{wf.matchedRuleName}</td>
                  <td>
                    <div className="stepper">
                      {wf.steps.map((s) => (
                        <span
                          key={s.id}
                          className={`step-node ${s.status.toLowerCase()}`}
                          title={
                            s.approverEmail
                              ? `${s.approverEmail} (${formatDateTime(s.decidedAtUtc)}): ${s.comment ?? ''}`
                              : trStatus(s.status)
                          }
                        >
                          {s.stepOrder}. {trRole(s.requiredRole)} ({trStatus(s.status)})
                        </span>
                      ))}
                    </div>
                  </td>
                  <td>
                    <span
                      className={`badge ${
                        wf.status === 'Approved'
                          ? 'badge-success'
                          : wf.status === 'Rejected'
                            ? 'badge-danger'
                            : 'badge-warning'
                      }`}
                    >
                      {trStatus(wf.status)}
                    </span>
                  </td>
                  <td>
                    {wf.status === 'InProgress' ? (
                      <div className="actions-row">
                        <button className="btn btn-success btn-sm" onClick={() => void handleApprove(wf)}>
                          <Check size={13} /> Onayla
                        </button>
                        <button className="btn btn-danger btn-sm" onClick={() => void handleReject(wf)}>
                          <X size={13} /> Reddet
                        </button>
                      </div>
                    ) : (
                      <span style={{ fontSize: 12, color: '#64748b' }}>{formatDateTime(wf.completedAtUtc)}</span>
                    )}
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
