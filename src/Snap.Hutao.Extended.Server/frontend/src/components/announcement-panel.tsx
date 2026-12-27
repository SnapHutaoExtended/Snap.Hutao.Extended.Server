'use client';

import { useEffect, useRef, useState } from 'react';
import { useFormatter, useTranslations } from 'next-intl';
import { ArrowUpRight, Eye, Megaphone, Pencil, RefreshCw } from 'lucide-react';
import { PageHeading } from './account-frame';
import { ActionProgress, PortalErrorNotice, SuccessNotice } from './portal-feedback';
import { AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { Textarea } from '@/components/ui/textarea';
import { errorKey, portalJson, web } from '@/lib/portal';

const endpoint = web + '/maintenance/announcements';
const locales = ['ALL', 'CHS', 'CHT', 'EN', 'DE', 'ES', 'FR', 'ID', 'IT', 'JP', 'KR', 'PT', 'RU', 'TH', 'TR', 'VI'];
const severity = ['info', 'success', 'warning', 'error'] as const;
const borders = ['border-l-primary', 'border-l-emerald-600', 'border-l-amber-500', 'border-l-rose-600'];
const blank = { title: '', content: '', locale: 'ALL', link: '', maxPresentVersion: '', severity: 0 };
type Draft = typeof blank;
type Entry = Draft & { id: number; revision: number; withdrawn: boolean; expired: boolean };
type Feed = { items: Entry[]; hasNext: boolean };

function entryPath(row: Entry) {
  return endpoint + '/' + row.id + '/' + row.locale;
}

export function AnnouncementPanel() {
  const t = useTranslations('announcements');
  const common = useTranslations('common');
  const format = useFormatter();
  const title = useRef<HTMLInputElement>(null);
  const [draft, setDraft] = useState(blank);
  const [editing, setEditing] = useState<Entry>();
  const [preview, setPreview] = useState<Entry>();
  const [withdraw, setWithdraw] = useState<Entry>();
  const [page, setPage] = useState(1);
  const [feed, setFeed] = useState<Feed>();
  const [reload, setReload] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [listError, setListError] = useState<string>();
  const [success, setSuccess] = useState<string>();

  useEffect(() => {
    const controller = new AbortController();
    portalJson<Feed>(endpoint + '?page=' + page, 'GET', undefined, controller.signal).then(result => {
      if (!controller.signal.aborted) setFeed(result);
    }, failure => { if (!controller.signal.aborted) setListError(errorKey(failure)); });
    return () => controller.abort();
  }, [page, reload]);

  function refresh(target = page) {
    setListError(undefined);
    setFeed(undefined);
    setPage(target);
    setReload(value => value + 1);
  }

  function change(patch: Partial<Draft>) {
    setPreview(undefined);
    setDraft(value => ({ ...value, ...patch }));
  }

  function start(row?: Entry) {
    setEditing(row);
    setDraft(row ? {
      title: row.title, content: row.content, severity: row.severity, locale: row.locale,
      link: row.link, maxPresentVersion: row.maxPresentVersion,
    } : blank);
    setError(undefined);
    setPreview(undefined);
    if (row) title.current?.focus();
  }

  async function act(action: 'preview' | 'publish' | 'withdraw') {
    if (busy || (action === 'publish' && !preview)) return;
    setBusy(true);
    setSuccess(undefined);
    setError(undefined);
    try {
      if (action === 'preview') {
        setPreview(await portalJson<Entry>(endpoint + '/preview', 'POST', draft));
        return;
      }
      if (action === 'withdraw' && withdraw) {
        await portalJson(entryPath(withdraw) + '/withdraw?revision=' + withdraw.revision, 'POST');
        if (editing && entryPath(editing) === entryPath(withdraw)) start();
        setSuccess(t('withdrawn'));
      } else if (action === 'publish') {
        const path = editing ? entryPath(editing) + '?revision=' + editing.revision : endpoint;
        await portalJson(path, editing ? 'PUT' : 'POST', draft);
        start();
        setSuccess(t('published'));
      }
      refresh(1);
    } catch (failure) {
      const code = errorKey(failure);
      setError(code);
      if (code === 'announcementConflict') {
        refresh();
        setPreview(undefined);
      }
    } finally {
      setWithdraw(undefined);
      setBusy(false);
    }
  }

  const submit = !editing ? t('publish') : editing.withdrawn || editing.expired ? t('republish') : t('update');
  return <>
    <PageHeading title={t('heading')} description={t('description')} />
    <PortalErrorNotice code={error} persistent />
    {success && <SuccessNotice>{success}</SuccessNotice>}
    <div className="grid min-w-0 items-start gap-5 xl:grid-cols-2">
      <Card className="min-w-0"><CardContent className="stack">
        <h2 className="flex items-center gap-2 text-lg font-semibold"><Megaphone size={19} />{editing ? t('edit') : t('new')}</h2>
        <form className="stack" onSubmit={event => { event.preventDefault(); void act('preview'); }}>
          <fieldset disabled={busy} className="stack min-w-0">
            <div className="field">
              <Label htmlFor="announcement-title">{t('title')}</Label>
              <Input ref={title} id="announcement-title" required maxLength={120} value={draft.title} onChange={e => change({ title: e.target.value })} />
            </div>
            <div className="field">
              <Label htmlFor="announcement-content">{t('content')}</Label>
              <Textarea id="announcement-content" required maxLength={4000} rows={5} value={draft.content} onChange={e => change({ content: e.target.value })} />
            </div>
            <div className="grid gap-3 sm:grid-cols-2">
              <div className="field">
                <Label htmlFor="announcement-locale">{t('locale')}</Label>
                <Select value={draft.locale} disabled={!!editing || busy} onValueChange={locale => change({ locale })}>
                  <SelectTrigger id="announcement-locale" className="w-full"><SelectValue /></SelectTrigger>
                  <SelectContent>{locales.map(key => <SelectItem key={key} value={key}>{key === 'ALL' ? t('all') : key}</SelectItem>)}</SelectContent>
                </Select>
              </div>
              <div className="field">
                <Label htmlFor="announcement-severity">{t('severity')}</Label>
                <Select value={String(draft.severity)} disabled={busy} onValueChange={value => change({ severity: Number(value) })}>
                  <SelectTrigger id="announcement-severity" className="w-full"><SelectValue /></SelectTrigger>
                  <SelectContent>{severity.map((key, i) => <SelectItem key={key} value={String(i)}>{t(key)}</SelectItem>)}</SelectContent>
                </Select>
              </div>
            </div>
            <div className="field">
              <Label htmlFor="announcement-link">{t('link')}</Label>
              <Input id="announcement-link" type="url" placeholder="https://" maxLength={2048} value={draft.link} onChange={e => change({ link: e.target.value })} />
            </div>
            <div className="field">
              <Label htmlFor="announcement-version">{t('maximum')}</Label>
              <Input id="announcement-version" maxLength={43} placeholder="2.1.10" value={draft.maxPresentVersion} onChange={e => change({ maxPresentVersion: e.target.value })} />
            </div>
            <div className="flex flex-wrap gap-2">
              <Button type="submit" variant="outline">{busy ? <ActionProgress /> : <Eye />}{t('preview')}</Button>
              {editing && <Button type="button" variant="ghost" onClick={() => start()}>{common('cancel')}</Button>}
            </div>
          </fieldset>
        </form>
        {preview && <section aria-live="polite" className={'grid gap-3 rounded-md border border-l-4 p-4 [overflow-wrap:anywhere] ' + borders[preview.severity]}>
          <p className="form-help">{t(severity[preview.severity])} · {preview.locale} {preview.maxPresentVersion && '≤ ' + preview.maxPresentVersion}</p>
          <h3 className="font-semibold">{preview.title}</h3>
          <p className="whitespace-pre-wrap text-sm leading-6">{preview.content}</p>
          {preview.link && <a href={preview.link} className="text-sm text-primary underline" target="_blank" rel="noopener noreferrer">{preview.link}<ArrowUpRight className="inline" size={14} /></a>}
          <Button className="justify-self-start" disabled={busy} onClick={() => act('publish')}>{submit}</Button>
        </section>}
      </CardContent></Card>
      <Card className="min-w-0"><CardContent className="stack">
        <div className="flex items-center justify-between gap-2">
          <h2 className="text-lg font-semibold">{t('history')}</h2>
          <Button variant="ghost" size="icon" aria-label={t('refresh')} disabled={busy} onClick={() => refresh()}><RefreshCw /></Button>
        </div>
        <PortalErrorNotice code={listError} persistent />
        {!feed && !listError && <p role="status" className="form-help">{common('loading')}</p>}
        {feed && feed.items.length === 0 && <p className="form-help">{t('empty')}</p>}
        {feed?.items.map(row => <article key={entryPath(row)} className="grid gap-2 border-t pt-4 [overflow-wrap:anywhere]">
          <p className="form-help">
            {row.withdrawn ? t('withdrawn') : row.expired ? t('expired') : t('live')} · {row.locale} · {format.dateTime(row.revision * 1000, { dateStyle: 'medium', timeStyle: 'short' })}
          </p>
          <h3 className="font-semibold">{row.title}</h3>
          <p className="line-clamp-3 whitespace-pre-wrap text-sm text-muted-foreground">{row.content}</p>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="outline" disabled={busy} onClick={() => start(row)}><Pencil />{t('edit')}</Button>
            {!row.withdrawn && !row.expired && <Button size="sm" variant="ghost" className="text-destructive" disabled={busy} onClick={() => setWithdraw(row)}>{t('withdraw')}</Button>}
          </div>
        </article>)}
        {feed && (feed.hasNext || page > 1) && <div className="flex flex-wrap gap-2">
          <Button variant="outline" disabled={busy || page === 1} onClick={() => refresh(page - 1)}>{t('previous')}</Button>
          <Button variant="outline" disabled={busy || !feed.hasNext} onClick={() => refresh(page + 1)}>{t('next')}</Button>
        </div>}
      </CardContent></Card>
    </div>
    <AlertDialog open={!!withdraw} onOpenChange={value => { if (!value && !busy) setWithdraw(undefined); }}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle className="[overflow-wrap:anywhere]">{t('withdrawTitle', { title: withdraw?.title ?? '' })}</AlertDialogTitle>
          <AlertDialogDescription>{t('withdrawHint')}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel disabled={busy}>{common('cancel')}</AlertDialogCancel>
          <Button variant="destructive" disabled={busy} onClick={() => act('withdraw')}>{t('withdraw')}</Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </>;
}
