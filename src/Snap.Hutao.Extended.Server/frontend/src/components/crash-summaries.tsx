'use client';

import { useState } from 'react';
import { useTranslations } from 'next-intl';
import { ActionProgress, PortalErrorNotice } from './portal-feedback';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table';
import { errorKey, portalJson, web } from '@/lib/portal';

const categories = ['other', 'database', 'network', 'storage', 'memory', 'component', 'state', 'reference'] as const;
type Report = { date: string; counts: { version: string; windows: number; category: number; count: number }[] };

export function CrashSummaries() {
  const t = useTranslations('crashes');
  const [report, setReport] = useState<Report>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();

  async function load() {
    if (busy) return;
    setBusy(true);
    setError(undefined);
    try {
      setReport(await portalJson<Report>(web + '/maintenance/crash-summaries'));
    } catch (failure) {
      setError(errorKey(failure));
    } finally {
      setBusy(false);
    }
  }

  return <>
    <h2 className="text-xl font-semibold">{t('heading')}</h2>
    <Card className="form-card"><CardContent className="stack">
      <p className="form-help">{t('description')}</p>
      <Button variant="outline" className="self-start" disabled={busy} onClick={load}>
        {busy && <ActionProgress />}{t(report ? 'refresh' : 'load')}
      </Button>
      <PortalErrorNotice code={error} persistent />
      {report && <div className="grid min-w-0 gap-2" aria-live="polite">
        <p className="form-help">{report.date} UTC</p>
        {report.counts.length === 0 ? <p>{t('empty')}</p> : <Table>
          <TableHeader><TableRow>
            <TableHead>{t('version')}</TableHead><TableHead>Windows</TableHead><TableHead>{t('category')}</TableHead>
            <TableHead className="text-right">{t('count')}</TableHead>
          </TableRow></TableHeader>
          <TableBody>{report.counts.map(row => <TableRow key={[row.version, row.windows, row.category].join('/')}>
            <TableCell>{row.version}</TableCell><TableCell>{row.windows}</TableCell>
            <TableCell>{t(categories[row.category])}</TableCell><TableCell className="text-right">{row.count}</TableCell>
          </TableRow>)}</TableBody>
        </Table>}
      </div>}
    </CardContent></Card>
  </>;
}
