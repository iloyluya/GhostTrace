import { useEffect, useState } from 'react';
import { api, type CaseInput } from '../lib/api';
import type { CaseSummary } from '../lib/types';
import { priorityLabel, statusLabel } from '../lib/format';
import { ErrorBox, Modal, Spinner, useToast } from './ui';

export function CaseFormModal({ open, onClose, existing, onSaved }: {
  open: boolean; onClose: () => void; existing?: CaseSummary | null; onSaved: (c: CaseSummary) => void;
}) {
  const toast = useToast();
  const [form, setForm] = useState<CaseInput & { tagText: string }>({ title: '', description: '', investigator: '', priority: 'Medium', status: 'Open', tagText: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Error | null>(null);

  useEffect(() => {
    if (!open) return;
    setError(null);
    setForm(existing
      ? {
          title: existing.title, description: existing.description, investigator: existing.investigator,
          priority: existing.priority, status: existing.status,
          tagText: existing.tags.filter((t) => !t.startsWith('challenge:')).join(', '),
        }
      : { title: '', description: '', investigator: '', priority: 'Medium', status: 'Open', tagText: '' });
  }, [open, existing]);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const payload: CaseInput = {
        title: form.title, description: form.description, investigator: form.investigator,
        priority: form.priority, status: form.status,
        tags: form.tagText.split(',').map((t) => t.trim()).filter(Boolean),
      };
      const saved = existing ? await api.updateCase(existing.id, payload) : await api.createCase(payload);
      toast(existing ? 'Vaka güncellendi' : `Vaka oluşturuldu: ${saved.caseNumber}`, 'success');
      onSaved(saved);
      onClose();
    } catch (e) {
      setError(e as Error);
    } finally {
      setBusy(false);
    }
  };

  const set = (k: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) =>
    setForm((f) => ({ ...f, [k]: e.target.value }));

  return (
    <Modal open={open} onClose={onClose} title={existing ? `Vakayı düzenle · ${existing.caseNumber}` : 'Yeni soruşturma dosyası'} footer={
      <>
        <button className="btn-ghost" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" onClick={submit} disabled={busy || !form.title.trim()}>{busy && <Spinner size={14} />} Kaydet</button>
      </>
    }>
      <div className="space-y-4">
        <ErrorBox error={error} />
        <div>
          <label className="label mb-1.5 block">Başlık *</label>
          <input className="input" value={form.title} onChange={set('title')} placeholder="ör. Muhasebe sunucusunda yetkisiz erişim" autoFocus maxLength={200} />
        </div>
        <div>
          <label className="label mb-1.5 block">Açıklama</label>
          <textarea className="input min-h-[110px]" value={form.description} onChange={set('description')} placeholder="Olayın özeti, kapsam, ilk gözlemler…" />
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
          <div>
            <label className="label mb-1.5 block">Durum</label>
            <select className="input" value={form.status} onChange={set('status')} disabled={existing?.status === 'Archived'}>
              {(['Open', 'InProgress', 'Closed'] as const).map((s) => <option key={s} value={s}>{statusLabel[s]}</option>)}
            </select>
          </div>
          <div>
            <label className="label mb-1.5 block">Öncelik</label>
            <select className="input" value={form.priority} onChange={set('priority')}>
              {(['Low', 'Medium', 'High', 'Critical'] as const).map((p) => <option key={p} value={p}>{priorityLabel[p]}</option>)}
            </select>
          </div>
          <div>
            <label className="label mb-1.5 block">Soruşturmacı</label>
            <input className="input" value={form.investigator} onChange={set('investigator')} placeholder="Ad Soyad" maxLength={120} />
          </div>
        </div>
        <div>
          <label className="label mb-1.5 block">Etiketler</label>
          <input className="input" value={form.tagText} onChange={set('tagText')} placeholder="virgülle ayırın: ransomware, iç tehdit" />
        </div>
      </div>
    </Modal>
  );
}
