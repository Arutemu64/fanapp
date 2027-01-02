import { expect, type Page, test } from '@playwright/test';

import { axeBuilder } from './support/axe';

export async function inspect(page: Page, name: string) {
	await expect
		.poll(() => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth))
		.toBe(true);
	await page.screenshot({ path: test.info().outputPath(name + '.png'), fullPage: true });
	const { violations } = await axeBuilder(page).analyze();
	expect(violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
}
