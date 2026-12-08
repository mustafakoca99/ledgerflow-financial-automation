import { useEffect, useState } from 'react';
import { ShieldCheck, RefreshCw, Send } from 'lucide-react';
import { api, formatDateTime } from '../api';
import type { AuditEntry, AuditIntegrityResult, OutboxMessage } from '../types';

export function AuditView() {
  const [logs, setLogs] = useState<AuditEntry[]>([]);
  const [outbox, setOutbox] = useState<OutboxMessage[]>([]);
  const [moduleFilter, setModuleFilter] = useState('');
  const [integrity, setIntegrity] = useState<AuditIntegrityResult | null>(null);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  async function load() {
    const [a, o] = await Promise.all([api.auditLogs(moduleFilter || undefined), api.outboxMessages()]);
    setLogs(a);
    setOutbox(o);
  }

  useEffect(() => {
    void load();
  }, [moduleFilter]);

  async function handleVerify() {
    const res = await api.verifyAuditIntegrity();
    setIntegrity(res);
  }

  async function handleDispatchOutbox() {
    const res = await api.processOutbox();
    setStatusMsg(`Dispatched ${res.processedCount} pending Outbox event(s) to EventBus / RabbitMQ.`);
    await load();
  }

  return (
    <div>
      {integrity && (
        <div className={`alert ${integrity.isIntact ? 'alert-success' : 'alert-error'}`}>
          <span>
            <strong>{integrity.isIntact ? 'CRYPTOGRAPHIC CHAIN VERIFIED' : 'INTEGRITY ALERT'}:</strong> {integrity.message}
          </span>
          <button className="btn btn-sm btn-secondary" onClick={() => setIntegrity(null)}>Dismiss</button>
        </div>
      )}
      {statusMsg && (
        <div className="alert alert-info">
          <span>{statusMsg}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setStatusMsg(null)}>Dismiss</button>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <h3 className="card-title">Immutable Financial Audit Trail (SHA-256 Hash-Chained)</h3>
            <select
              value={moduleFilter}
              onChange={(e) => setModuleFilter(e.target.value)}
              style={{ padding: '6px 10px', borderRadius: 7, border: '1px solid #e2e8f0', fontSize: 12.5 }}
            >
              <option value="">All Modules</option>
              <option value="Identity">Identity</option>
              <option value="Invoices">Invoices</option>
              <option value="Approvals">Approvals</option>
              <option value="Payments">Payments</option>
              <option value="Ledger">Ledger</option>
              <option value="Reconciliation">Reconciliation</option>
            </select>
          </div>
          <div className="actions-row">
            <button className="btn btn-success btn-sm" onClick={() => void handleVerify()}>
              <ShieldCheck size={14} /> Verify Hash Chain
            </button>
            <button className="btn btn-secondary btn-sm" onClick={() => void load()}>
              <RefreshCw size={14} /> Refresh
            </button>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>#</th>
                <th>Timestamp (UTC)</th>
                <th>Module &amp; Action</th>
                <th>Actor</th>
                <th>Entity</th>
                <th>SHA-256 Entry Hash</th>
              </tr>
            </thead>
            <tbody>
              {logs.map((log) => (
                <tr key={log.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{log.sequenceNumber}</td>
                  <td style={{ fontSize: 12 }}>{formatDateTime(log.timestampUtc)}</td>
                  <td>
                    <span className="badge badge-info" style={{ marginRight: 6 }}>{log.module}</span>
                    <strong>{log.action}</strong>
                  </td>
                  <td style={{ fontSize: 12 }}>
                    <div>{log.actorEmail}</div>
                    <div style={{ color: '#64748b' }}>{log.actorRoles || 'System'}</div>
                  </td>
                  <td className="mono" style={{ fontSize: 11.5 }}>
                    {log.entityType}<br />
                    <span style={{ color: '#64748b' }}>{log.entityId.slice(0, 12)}...</span>
                  </td>
                  <td className="mono" style={{ fontSize: 11, color: '#047857' }} title={log.entryHash}>
                    {log.entryHash.slice(0, 18)}…
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3 className="card-title">Transactional Outbox Queue (RabbitMQ / Event Pipeline)</h3>
          <button className="btn btn-primary btn-sm" onClick={() => void handleDispatchOutbox()}>
            <Send size={13} /> Dispatch Pending Batch Now
          </button>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Event Type</th>
                <th>Occurred (UTC)</th>
                <th>Processed (UTC)</th>
                <th>Status</th>
                <th>Retries</th>
                <th>Payload</th>
              </tr>
            </thead>
            <tbody>
              {outbox.slice(0, 20).map((m) => (
                <tr key={m.id}>
                  <td className="mono" style={{ fontWeight: 600 }}>{m.eventType}</td>
                  <td style={{ fontSize: 12 }}>{formatDateTime(m.occurredOnUtc)}</td>
                  <td style={{ fontSize: 12 }}>{formatDateTime(m.processedOnUtc)}</td>
                  <td>
                    <span className={`badge ${m.status === 1 ? 'badge-success' : m.status === 0 ? 'badge-warning' : 'badge-danger'}`}>
                      {m.status === 1 ? 'Processed' : m.status === 0 ? 'Pending' : m.status === 2 ? 'Retrying' : 'DeadLettered'}
                    </span>
                  </td>
                  <td className="mono">{m.retryCount}</td>
                  <td className="mono" style={{ fontSize: 11, color: '#475569', maxWidth: 360, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                    {m.payload}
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
