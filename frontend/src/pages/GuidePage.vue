<script setup lang="ts">
import { useTitle } from '@vueuse/core';
import { computed } from 'vue';

import { m } from '#lib/paraglide/messages.js';

import { articles } from '../guide/articles';
import GuidePicker from '../guide/GuidePicker.vue';
import MissingPage from './MissingPage.vue';

const props = defineProps<{ slug: string }>();
const article = computed(() => articles.find((item) => item.slug === props.slug));
useTitle(() => m.document_title({ title: article.value?.title ?? m.error_title_not_found() }));
</script>
<template>
	<div v-if="article" class="mx-auto max-w-2xl">
		<h1 class="mb-4 text-headline wrap-anywhere text-primary-600 dark:text-primary-200">
			{{ article.title }}
		</h1>
		<article
			class="rounded-2xl border bg-card p-5 text-body leading-relaxed sm:p-6 [&_a]:font-medium [&_a]:text-primary [&_a]:underline [&_a]:underline-offset-4 [&_h2]:mt-6 [&_h2]:font-display [&_h2]:text-section [&_li]:mt-1.5 [&_p]:mt-3 [&_p:first-child]:mt-0 [&_ul]:mt-3 [&_ul]:list-disc [&_ul]:ps-5"
		>
			<component :is="article.content" />
		</article>
		<GuidePicker />
	</div>
	<MissingPage v-else :manage-title="false" />
</template>
