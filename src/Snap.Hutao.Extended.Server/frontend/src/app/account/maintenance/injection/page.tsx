import type { Metadata } from 'next';
import { InjectionSettingsPanel } from '@/components/injection-settings-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <InjectionSettingsPanel />;
}
