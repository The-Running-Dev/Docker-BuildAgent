// The Build Agent site's Docusaurus configuration.
//
// docs-template is a pinned copy of the generic Docusaurus-Template, whose own configuration
// publishes the template's sample docs, pages and portfolio. This file replaces it: every build
// (the Docs workflow, the Dockerfile and scripts/build-docs-local.ps1) copies it over
// docs-template/docusaurus.config.ts first, so it runs from docs-template. Imports and the paths
// below are therefore relative to docs-template, not to this folder.
import { themes as prismThemes } from 'prism-react-renderer';
import type { Config } from '@docusaurus/types';
import type * as Preset from '@docusaurus/preset-classic';
import * as fs from 'fs';
import * as path from 'path';
import { PreBuild } from '../documentation/scripts/pre-build';

const version = PreBuild.getVersion();

// One navbar link per standalone page (documentation/src/pages), except the home page.
const pagesDir = path.resolve(__dirname, '../documentation/src/pages');
const navbarLinks = fs
  .readdirSync(pagesDir)
  .filter((file) => file.endsWith('.md') && path.parse(file).name.toLowerCase() !== 'index')
  .sort()
  .map((file) => {
    const name = path.parse(file).name;
    return {
      label: name.replace(/[-_]/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase()),
      to: `/${name}`,
      position: 'left' as const,
    };
  });

const config: Config = {
  title: 'Build Agent',
  tagline: 'Smart automation for DevOps teams and CI/CD pipelines',
  url: 'https://build-agent.subzerodev.com',
  baseUrl: '/',
  trailingSlash: false,
  favicon: 'img/favicon.ico',
  projectName: 'build-agent',
  organizationName: 'the-running-dev',
  onBrokenLinks: 'warn',
  markdown: {
    mermaid: true,
    hooks: {
      onBrokenMarkdownLinks: 'warn',
    },
  },
  themes: ['@docusaurus/theme-mermaid'],
  plugins: [
    // The template's 404 page links to /demos, which this site does not have.
    // Its NotFound theme imports components/Custom404 by relative path, which
    // a site theme override cannot replace, so the module is swapped at bundle time.
    () => ({
      name: 'build-agent-not-found',
      configureWebpack: (_config, _isServer, utils) => ({
        plugins: [
          new utils.currentBundler.instance.NormalModuleReplacementPlugin(
            /components[\\/]Custom404$/,
            path.resolve(__dirname, '../documentation/src/components/NotFound.tsx')
          ),
        ],
      }),
    }),
  ],
  // The two flags v4: true turned on up to Docusaurus 3.9. From 3.10 the shortcut also turns on the
  // Rspack-based "faster" build, which needs the @docusaurus/faster package the template does not
  // install, and turns off MDX 1 compatibility, which fails on the HTML comment markers that
  // scripts/sync-site-home.ps1 and `build forge --change-log-source releases` write into the pages.
  future: {
    v4: {
      removeLegacyPostBuildHeadAttribute: true,
      useCssCascadeLayers: true,
    },
  },
  i18n: {
    defaultLocale: 'en',
    locales: ['en'],
  },
  presets: [
    [
      'classic',
      {
        docs: {
          path: '../documentation/docs',
          sidebarPath: '../documentation/sidebars.ts',
          routeBasePath: 'docs',
        },
        pages: {
          path: '../documentation/src/pages',
        },
        blog: false,
        theme: {
          customCss: '../documentation/src/css/custom.css',
        },
      } satisfies Preset.Options,
    ],
  ],
  themeConfig: {
    image: 'img/docusaurus-social-card.jpg',
    navbar: {
      title: 'Build Agent',
      logo: {
        alt: 'Build Agent Logo',
        src: 'img/logo.svg',
      },
      hideOnScroll: false,
      items: [
        {
          type: 'doc',
          docId: 'index',
          position: 'left',
          label: 'Docs',
        },
        {
          label: `v${version}`,
          position: 'right',
          href: '#',
        },
        {
          href: 'https://github.com/The-Running-Dev/Docker-BuildAgent',
          label: 'GitHub',
          position: 'right',
        },
        {
          href: 'https://github.com/The-Running-Dev/Docker-BuildAgent/releases',
          label: 'Releases',
          position: 'right',
        },
        {
          href: 'https://ghcr.io/the-running-dev/build-agent',
          label: 'Container Registry',
          position: 'right',
        },
        ...navbarLinks,
      ],
    },
    prism: {
      theme: prismThemes.github,
      darkTheme: prismThemes.dracula,
    },
  } satisfies Preset.ThemeConfig,
};

export default config;
