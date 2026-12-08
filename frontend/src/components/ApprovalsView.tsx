import { useEffect, useState } from 'react';
import { Check, X, ShieldAlert } from 'lucide-react';
import { api, ApiError, formatDateTime, formatMoney } from '../api';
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
    const comment = window.prompt(`Approve step ${wf.currentStepOrder} (${wf.currentRequiredRole}) for ${wf.invoiceNumber}:`, 'Verified and approved.');
    if (comment === null) return;
    setFeedback(null);
    try {
      const updated = await api.approveWorkflow(wf.id, comment, wf.version);
      setFeedback({
        type: 'success',
        text: updated.status === 'Approved'
          ? `Workflow fully approved! AP accrual double-entry journal posted automatically for ${wf.invoiceNumber}.`
          : `Step approved! Escalated to ${updated.currentRequiredRole}.`,
      });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Approval failed.' });
    }
  }

  async function handleReject(wf: ApprovalWorkflow) {
    const reason = window.prompt(`Reject ${wf.invoiceNumber} — Enter mandatory rejection reason:`);
    if (!reason) return;
    setFeedback(null);
    try {
      await api.rejectWorkflow(wf.id, reason, wf.version);
      setFeedback({ type: 'success', text: `Workflow for ${wf.invoiceNumber} rejected.` });
      await load();
    } catch (err) {
      setFeedback({ type: 'error', text: err instanceof ApiError ? err.message : 'Rejection failed.' });
    }
  }

  return (
    <div>
      {feedback && (
        <div className={`alert ${feedback.type === 'success' ? 'alert-success' : 'alert-error'}`}>
          <span>{feedback.text}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setFeedback(null)}>Dismiss</button>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Multi-Stage Approval Authority Matrix</h3>
          <span className="badge badge-info">
            <ShieldAlert size={12} /> Segregation of Duties Enforced
          </span>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Policy Tier</th>
                <th className="text-right">Min Threshold</th>
                <th className="text-right">Max Threshold</th>
                <th>Sequential Approval Chain</th>
              </tr>
            </thead>
            <tbody>
              {rules.map((r) => (
                <tr key={r.id}>
                  <td style={{ fontWeight: 600 }}>{r.name}</td>
                  <td className="text-right mono">{formatMoney(r.minAmount)}</td>
                  <td className="text-right mono">{r.maxAmount ? formatMoney(r.maxAmount) : 'Unlimited'}</td>
                  <td>
                    <div className="stepper">
                      {r.requiredRoles.map((role, idx) => (
                        <span key={role} className="step-node">
                          {idx + 1}. {role}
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
          <h3 className="card-title">Approval Workflows</h3>
          <span style={{ fontSize: 12, color: '#64748b' }}>
            Signed in as <strong>{user.fullName}</strong> ({user.roles.join(', ')})
          </span>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Invoice &amp; Vendor</th>
                <th className="text-right">Amount</th>
                <th>Policy</th>
                <th>Stage Progress</th>
                <th>Status</th>
                <th>Decision</th>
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
                          title={s.approverEmail ? `${s.approverEmail} (${formatDateTime(s.decidedAtUtc)}): ${s.comment ?? ''}` : s.status}
                        >
                          {s.stepOrder}. {s.requiredRole} ({s.status})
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
                      {wf.status}
                    </span>
                  </td>
                  <td>
                    {wf.status === 'InProgress' ? (
                      <div className="actions-row">
                        <button className="btn btn-success btn-sm" onClick={() => void handleApprove(wf)}>
                          <Check size={13} /> Approve
                        </button>
                        <button className="btn btn-danger btn-sm" onClick={() => void handleReject(wf)}>
                          <X size={13} /> Reject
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
