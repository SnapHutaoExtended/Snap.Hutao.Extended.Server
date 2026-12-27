import type { NextConfig } from 'next';
import createNextIntlPlugin from 'next-intl/plugin';

// Development and offline browser fixtures have their own copies of the build.
const assets = process.env.NODE_ENV === 'development' || process.env.PORTAL_LOCAL_FIXTURES === '1'
  ? ''
  : 'https://static-hutao.dakang233.com';

const config: NextConfig = {
  assetPrefix: assets,
  env: { NEXT_PUBLIC_PORTAL_ASSETS: assets },
  output: 'export',
  trailingSlash: true,
  poweredByHeader: false,
};

export default createNextIntlPlugin()(config);
