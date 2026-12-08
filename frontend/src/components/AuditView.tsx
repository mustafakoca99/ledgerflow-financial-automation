import { useEffect, useState } from 'react';
import { ShieldCheck, RefreshCw, Send } from 'lucide-react';
import { api, formatDateTime, trModule } from '../api';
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
    setStatusMsg(`${res.processedCount} bekleyen Outbox olayı olay hattına / RabbitMQ'ya iletildi.`);
    await load();
  }

  return (
    <div>
      {integrity && (
        <div className={`alert ${integrity.isIntact ? 'alert-success' : 'alert-error'}`}>
          <span>
            <strong>{integrity.isIntact ? 'KRİPTOGRAFİK ZİNCİR DOĞRULANDI' : 'BÜTÜNLÜK İHLALİ TESPİT EDİLDİ'}:</strong>{' '}
            {integrity.isIntact
              ? `Toplam ${integrity.totalChecked} denetim kaydının SHA-256 hash zinciri eksiksiz ve değiştirilmemiş.`
              : integrity.message}
          </span>
          <button className="btn btn-sm btn-secondary" onClick={() => setIntegrity(null)}>Kapat</button>
        </div>
      )}
      {statusMsg && (
        <div className="alert alert-info">
          <span>{statusMsg}</span>
          <button className="btn btn-sm btn-secondary" onClick={() => setStatusMsg(null)}>Kapat</button>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <h3 className="card-title">Değiştirilemez Denetim İzi (SHA-256 Hash Zincirli)</h3>
            <select
              value={moduleFilter}
              onChange={(e) => setModuleFilter(e.target.value)}
              style={{ padding: '6px 10px', borderRadius: 7, border: '1px solid #e2e8f0', fontSize: 12.5 }}
            >
              <option value="">Tüm Modüller</option>
              <option value="Identity">Kimlik</option>
              <option value="Invoices">Faturalar</option>
              <option value="Approvals">Onaylar</option>
              <option value="Payments">Ödemeler</option>
              <option value="Ledger">Muhasebe</option>
              <option value="Reconciliation">Mutabakat</option>
            </select>
          </div>
          <div className="actions-row">
            <button className="btn btn-success btn-sm" onClick={() => void handleVerify()}>
              <ShieldCheck size={14} /> Hash Zincirini Doğrula
            </button>
            <button className="btn btn-secondary btn-sm" onClick={() => void load()}>
              <RefreshCw size={14} /> Yenile
            </button>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>#</th>
                <th>Zaman (UTC)</th>
                <th>Modül ve İşlem</th>
                <th>Kullanıcı</th>
                <th>Kayıt</th>
                <th>SHA-256 Özet (Hash)</th>
              </tr>
            </thead>
            <tbody>
              {logs.map((log) => (
                <tr key={log.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{log.sequenceNumber}</td>
                  <td style={{ fontSize: 12 }}>{formatDateTime(log.timestampUtc)}</td>
                  <td>
                    <span className="badge badge-info" style={{ marginRight: 6 }}>{trModule(log.module)}</span>
                    <strong>{log.action}</strong>
                  </td>
                  <td style={{ fontSize: 12 }}>
                    <div>{log.actorEmail}</div>
                    <div style={{ color: '#64748b' }}>{log.actorRoles || 'Sistem'}</div>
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
          <h3 className="card-title">Transactional Outbox Kuyruğu (RabbitMQ / Olay Akışı)</h3>
          <button className="btn btn-primary btn-sm" onClick={() => void handleDispatchOutbox()}>
            <Send size={13} /> Bekleyenleri Şimdi İlet
          </button>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Olay Türü</th>
                <th>Oluşma Zamanı</th>
                <th>İşlenme Zamanı</th>
                <th>Durum</th>
                <th>Deneme</th>
                <th>İçerik (Payload)</th>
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
                      {m.status === 1 ? 'İletildi' : m.status === 0 ? 'Bekliyor' : m.status === 2 ? 'Tekrar Deneniyor' : 'Dead-Letter'}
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
