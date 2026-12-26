import type { Metadata } from 'next';
import { PortalShell } from '@/components/portal-chrome';
import { LocaleProvider } from '@/components/locale-provider';
import { ToastProvider } from '@/components/toast-provider';
import './globals.css';

export const metadata: Metadata = {
  title: { default: 'Snap.Hutao.Extended', template: '%s · Snap.Hutao.Extended' },
  description: '使用胡桃通行证管理云端祈愿记录、兑换码和开发者许可。',
  icons: { icon: `${process.env.NEXT_PUBLIC_PORTAL_ASSETS}/favicon.ico` },
};

const themeScript = "try{var t=localStorage.getItem('hutao-theme');document.documentElement.classList.toggle('dark',t==='dark'||(t!=='light'&&matchMedia('(prefers-color-scheme: dark)').matches))}catch{}";

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="zh-CN" suppressHydrationWarning>
      <head><script dangerouslySetInnerHTML={{ __html: themeScript }} /></head>
      <body>
        <LocaleProvider><ToastProvider><PortalShell>{children}</PortalShell></ToastProvider></LocaleProvider>
      </body>
    </html>
  );
}
