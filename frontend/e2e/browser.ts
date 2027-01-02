import { test as base, expect } from '@playwright/test';

import { type ConsoleGuard, watchConsole } from './support/console';
export { expect };
export const test = base.extend<{ consoleErrors: ConsoleGuard }>({
	consoleErrors: [
		async ({ page }, use) => {
			const { guard, assertClean } = watchConsole(page);
			await use(guard);
			assertClean();
		},
		{ auto: true }
	]
});
