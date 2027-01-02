import { defineConfig, devices } from '@playwright/test';

const baseURL = 'http://localhost:4181';
export default defineConfig({
	testDir: 'e2e',
	testIgnore: '**/gallery/**',
	workers: process.env.CI ? 2 : 3,
	forbidOnly: !!process.env.CI,
	retries: process.env.CI ? 1 : 0,
	reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : [['list']],
	use: { baseURL, serviceWorkers: 'block', trace: 'retain-on-failure' },
	projects: [
		{
			name: 'desktop-chromium',
			testMatch: '**/{accessibility,navigation,smoke,home,notifications}.spec.ts',
			use: { ...devices['Desktop Chrome'] }
		},
		{ name: 'mobile-chromium', use: { ...devices['Pixel 7'] } },
		{ name: 'mobile-webkit', use: { ...devices['iPhone 13'] } }
	],
	webServer: {
		command: 'pnpm build && pnpm preview --host localhost --port 4181 --strictPort',
		wait: { stdout: /Local:/ },
		timeout: 180000
	}
});
