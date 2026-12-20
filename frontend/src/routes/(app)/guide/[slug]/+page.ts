import { error } from '@sveltejs/kit';

import { guideArticles } from '#lib/data/guideArticles.js';

import type { PageLoad } from './$types';

export const load: PageLoad = ({ params }) => {
	const article = guideArticles.find((candidate) => candidate.slug === params.slug);
	if (!article) {
		error(404);
	}
	return {
		article,
		title: article.title
	};
};
