import type { Component } from 'vue';

import { Drama, Gamepad2, Palette, ShieldCheck, Store, Tent, Trophy } from '@lucide/vue';

const icons = {
	entry: ShieldCheck,
	stage: Drama,
	fair: Store,
	authors: Palette,
	stands: Tent,
	contests: Trophy,
	play: Gamepad2
};
interface ArticleModule {
	default: Component;
	title: string;
	description: string;
	icon: keyof typeof icons;
	order: number;
	section?: 'important' | 'activities';
}

const modules = import.meta.glob<ArticleModule>('../content/guide/*.md', { eager: true });
export const articles = Object.entries(modules)
	.map(([file, article]) => ({
		slug: file.slice(file.lastIndexOf('/') + 1, file.lastIndexOf('.')),
		title: article.title,
		description: article.description,
		section: article.section ?? 'activities',
		order: article.order,
		icon: icons[article.icon],
		content: article.default
	}))
	.sort((a, b) => a.order - b.order);
