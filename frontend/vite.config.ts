import { paraglideVitePlugin } from '@inlang/paraglide-js';
import { sentryVitePlugin } from '@sentry/vite-plugin';
import tailwindcss from '@tailwindcss/vite';
import vue from '@vitejs/plugin-vue';
import Icons from 'unplugin-icons/vite';
import Markdown from 'unplugin-vue-markdown/vite';
import { loadEnv } from 'vite';
import { imagetools } from 'vite-imagetools';
import { VitePWA } from 'vite-plugin-pwa';
import { defineConfig } from 'vitest/config';

import messages from './messages/ru.json' with { type: 'json' };

export default defineConfig(({ mode }) => {
	const env = loadEnv(mode, '..', [
		'VITE_API_PROXY_TARGET',
		'APP_VERSION',
		'APP_BUILD',
		'SENTRY_',
		'FRONTEND_PORT'
	]);
	const upload = {
		org: env.SENTRY_ORG,
		project: env.SENTRY_PROJECT,
		url: env.SENTRY_URL,
		authToken: env.SENTRY_AUTH_TOKEN
	};
	const canUpload = mode === 'production' && Object.values(upload).every(Boolean);
	return {
		define: {
			__APP_VERSION__: JSON.stringify(env.APP_VERSION ?? ''),
			__APP_BUILD__: JSON.stringify(env.APP_BUILD ?? '')
		},
		plugins: [
			{
				name: 'shell-copy',
				transformIndexHtml(html) {
					return html
						.replaceAll('__STARTUP_FAILED__', messages.startup_failed)
						.replaceAll('__STARTUP_RELOAD__', messages.startup_reload)
						.replaceAll('__SHARE_DESCRIPTION__', messages.share_description);
				}
			},
			VitePWA({
				strategies: 'injectManifest',
				srcDir: 'worker',
				filename: 'service-worker.ts',
				injectRegister: false,
				manifest: false,
				injectManifest: {
					globPatterns: [
						'index.html',
						'manifest.json',
						'icons/*.{png,svg}',
						'_app/immutable/**/*.{js,css,woff2,svg,wasm}'
					],
					globIgnores: ['**/*-greek-*.woff2', '**/*-vietnamese-*.woff2'],
					dontCacheBustURLsMatching: /^_app\/immutable\//,
					manifestTransforms: [
						(entries) => ({
							manifest: entries.map((entry) =>
								entry.url === 'index.html'
									? {
											...entry,
											url: '200.html',
											revision: `${entry.revision ?? ''}-__FANFAN_SHELL__`
										}
									: entry
							),
							warnings: []
						})
					]
				}
			}),
			vue({ include: [/\.vue$/, /\.md$/] }),
			Markdown({ exportFrontmatter: true }),
			tailwindcss(),
			imagetools(),
			Icons({ compiler: 'vue3' }),
			paraglideVitePlugin({
				project: './project.inlang',
				outdir: './src/lib/paraglide',
				strategy: ['baseLocale'],
				outputStructure: 'message-modules',
				emitTsDeclarations: true
			}),
			canUpload &&
				sentryVitePlugin({
					...upload,
					release: { name: env.APP_BUILD || undefined },
					sourcemaps: { delete: true }
				})
		],
		build: { sourcemap: canUpload ? 'hidden' : false, assetsDir: '_app/immutable' },
		server: {
			port: Number(env.FRONTEND_PORT ?? 3000),
			strictPort: true,
			proxy: {
				'/api': {
					target: env.VITE_API_PROXY_TARGET ?? 'http://localhost:8000',
					changeOrigin: true,
					xfwd: true,
					rewrite: (path) => path.replace(/^\/api/, '')
				}
			}
		},
		preview: {
			proxy: {}
		},
		test: {
			maxWorkers: 3,
			coverage: {
				provider: 'v8',
				include: ['src/**/*.ts', 'worker/*.ts'],
				exclude: [
					'**/*.d.ts',
					'**/*.test.ts',
					'src/lib/api/generated/**',
					'src/lib/paraglide/**',
					'src/lib/testing/**'
				],
				reporter: ['text-summary', 'json-summary', 'html']
			},
			include: ['src/**/*.test.ts'],
			restoreMocks: true,
			unstubGlobals: true
		}
	};
});
