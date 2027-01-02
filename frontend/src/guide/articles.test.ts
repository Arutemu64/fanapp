import { expect, test } from 'vitest';

import { articles } from './articles';

test('the guide index uses the published slugs and frontmatter order', () => {
	expect(articles.filter((a) => a.section === 'important').map((a) => a.slug)).toEqual(['entry']);
	expect(articles.filter((a) => a.section === 'activities').map((a) => a.slug)).toEqual([
		'stage',
		'fair',
		'authors',
		'stands',
		'contests',
		'play-and-photo'
	]);
	for (const article of articles) {
		expect(article.title).toBeTruthy();
		expect(article.description).toBeTruthy();
		expect(article.icon).toBeDefined();
		expect(article.content).toBeDefined();
	}
});
