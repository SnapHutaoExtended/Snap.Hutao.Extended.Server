'use client';

import { useTranslations } from 'next-intl';
import { Plus, Save, Trash2 } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { errorKey, portalJson, web } from '@/lib/portal';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';

type PolicyMode = 'Disabled' | 'Global' | 'SelectedMachines';
type Machine = { deviceHash: string; note: string | null; expiresAtUtc: string | null; createdAtUtc: string; active: boolean };
type InjectionState = {
  mode: PolicyMode;
  revision: string;
  availableGameVersions: string[];
  artifactDirectoryConfigured: boolean;
  leaseSigningConfigured: boolean;
  leaseLifetimeSeconds: number;
  machines: Machine[];
};

const endpoint = web + '/maintenance/injection';
const modes: PolicyMode[] = ['Disabled', 'Global', 'SelectedMachines'];

export function InjectionSettingsPanel() {
  const t = useTranslations('injectionSettings');
  const common = useTranslations('common');
  const [state, setState] = useState<InjectionState>();
  const [mode, setMode] = useState<PolicyMode>('Disabled');
  const [deviceId, setDeviceId] = useState('');
  const [note, setNote] = useState('');
  const [expires, setExpires] = useState('');
  const [attempt, setAttempt] = useState(0);
  const [error, setError] = useState<string>();
  const [saved, setSaved] = useState<string>();
  const [busy, setBusy] = useState<'policy' | 'machine' | string>();
  const locked = useRef(false);

  function populate(value: InjectionState) {
    setState(value);
    setMode(value.mode);
  }

  useEffect(() => {
    let current = true;
    portalJson<InjectionState>(endpoint).then(
      (value) => { if (current) populate(value); },
      (failure) => { if (current) setError(errorKey(failure)); },
    );
    return () => { current = false; };
  }, [attempt]);

  async function savePolicy(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!state || locked.current) return;
    locked.current = true;
    setBusy('policy');
    setSaved(undefined);
    setError(undefined);
    try {
      await portalJson(endpoint + '/policy', 'PUT', { Mode: mode, ExpectedRevision: state.revision });
      setSaved(t('policySaved'));
      setAttempt(attempt + 1);
    } catch (failure) {
      const code = errorKey(failure);
      setError(code);
      if (code === 'injectionConflict') setAttempt(attempt + 1);
    } finally {
      locked.current = false;
      setBusy(undefined);
    }
  }

  async function grantMachine(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current || !deviceId.trim()) return;
    locked.current = true;
    setBusy('machine');
    setSaved(undefined);
    setError(undefined);
    try {
      await portalJson(endpoint + '/machines', 'POST', {
        DeviceId: deviceId.trim(),
        Note: note.trim() || undefined,
        ExpiresAtUtc: expires ? new Date(expires).toISOString() : undefined,
      });
      setDeviceId('');
      setNote('');
      setExpires('');
      setSaved(t('machineSaved'));
      setAttempt(attempt + 1);
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      locked.current = false;
      setBusy(undefined);
    }
  }

  async function revokeMachine(deviceHash: string) {
    if (locked.current) return;
    locked.current = true;
    setBusy(deviceHash);
    setSaved(undefined);
    setError(undefined);
    try {
      await portalJson(endpoint + '/machines/' + deviceHash, 'DELETE');
      setSaved(t('machineRevoked'));
      setAttempt(attempt + 1);
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      locked.current = false;
      setBusy(undefined);
    }
  }

  return <>
    <h2 className="text-xl font-semibold">{t('title')}</h2>
    <p className="form-help">{t('description')}</p>
    <PortalErrorNotice code={error} />
    {saved && <SuccessNotice>{saved}</SuccessNotice>}
    {!state ? (
      error ? <Button variant="outline" className="self-start" onClick={() => { setError(undefined); setAttempt(attempt + 1); }}>{common('retry')}</Button>
        : <div role="status" aria-label={common('loading')}><Skeleton className="h-56 w-full max-w-xl" /></div>
    ) : <>
      <Card className="form-card"><CardContent className="stack">
        <div className="flex flex-wrap gap-2">
          <Badge variant={state.availableGameVersions.length ? 'secondary' : 'destructive'}>{t('versions')}: {state.availableGameVersions.join(', ') || t('none')}</Badge>
          <Badge variant={state.leaseSigningConfigured ? 'secondary' : 'destructive'}>{t('leaseSigning')}: {t(state.leaseSigningConfigured ? 'configured' : 'missing')}</Badge>
          <Badge variant={state.artifactDirectoryConfigured ? 'secondary' : 'destructive'}>{t('artifactStore')}: {t(state.artifactDirectoryConfigured ? 'configured' : 'missing')}</Badge>
        </div>
        <p className="form-help">{t('leaseHelp', { seconds: state.leaseLifetimeSeconds })}</p>
        <form className="stack" aria-busy={busy === 'policy'} onSubmit={savePolicy}>
          <div className="field">
            <Label htmlFor="injection-mode">{t('mode')}</Label>
            <Select value={mode} onValueChange={(value) => setMode(value as PolicyMode)} disabled={!!busy}>
              <SelectTrigger id="injection-mode" className="w-full"><SelectValue /></SelectTrigger>
              <SelectContent>{modes.map((item) => <SelectItem key={item} value={item}>{t(item)}</SelectItem>)}</SelectContent>
            </Select>
            <p className="form-help">{t('mode' + mode + 'Help')}</p>
          </div>
          <Button className="self-start" type="submit" disabled={!!busy}>
            {busy === 'policy' ? <ActionProgress /> : <Save />}{t('savePolicy')}
          </Button>
        </form>
      </CardContent></Card>

      <h3 className="text-lg font-semibold">{t('machines')}</h3>
      <p className="form-help">{t('machinesHelp')}</p>
      <Card className="form-card"><CardContent>
        <form className="stack" aria-busy={busy === 'machine'} onSubmit={grantMachine}>
          <div className="field">
            <Label htmlFor="injection-device">{t('deviceId')}</Label>
            <Input id="injection-device" autoComplete="off" spellCheck={false} maxLength={128} value={deviceId} onChange={(event) => setDeviceId(event.target.value)} disabled={!!busy} required />
          </div>
          <div className="field">
            <Label htmlFor="injection-note">{t('note')}</Label>
            <Input id="injection-note" autoComplete="off" maxLength={200} value={note} onChange={(event) => setNote(event.target.value)} disabled={!!busy} />
          </div>
          <div className="field">
            <Label htmlFor="injection-expires">{t('expires')}</Label>
            <Input id="injection-expires" type="datetime-local" value={expires} onChange={(event) => setExpires(event.target.value)} disabled={!!busy} />
            <p className="form-help">{t('expiresHelp')}</p>
          </div>
          <Button className="self-start" type="submit" disabled={!!busy || !deviceId.trim()}>
            {busy === 'machine' ? <ActionProgress /> : <Plus />}{t('grant')}
          </Button>
        </form>
      </CardContent></Card>

      <div className="stack">
        {state.machines.length === 0 ? <p className="form-help">{t('empty')}</p> : state.machines.map((machine) => (
          <Card key={machine.deviceHash}><CardContent className="setting-row">
            <div>
              <code className="text-xs break-all">{machine.deviceHash}</code>
              <p>{machine.note || t('noNote')} · {t(machine.active ? 'active' : 'inactive')}{machine.expiresAtUtc ? ' · ' + t('expiresAt', { date: new Date(machine.expiresAtUtc).toLocaleString() }) : ''}</p>
            </div>
            <Button type="button" variant="outline" size="sm" disabled={!!busy} onClick={() => void revokeMachine(machine.deviceHash)} aria-label={t('revoke')}>
              {busy === machine.deviceHash ? <ActionProgress /> : <Trash2 />}{t('revoke')}
            </Button>
          </CardContent></Card>
        ))}
      </div>
    </>}
  </>;
}
