import type { Metadata } from 'next';
import { AnnouncementPanel } from '@/components/announcement-panel';

export const metadata: Metadata = { robots: { index: false, follow: false } };

export default function Page() {
  return <AnnouncementPanel />;
}
