<script setup lang="ts">
import DOMPurify from 'dompurify';
import { useTemplateRef, watchPostEffect } from 'vue';

const props = defineProps<{ body: string }>();
const content = useTemplateRef<HTMLDivElement>('content');

watchPostEffect(() => {
	if (!content.value) return;
	// Match NotificationHtml.cs even when the feed comes from the offline cache.
	const fragment = DOMPurify.sanitize(props.body, {
		RETURN_DOM_FRAGMENT: true,
		ALLOWED_TAGS: ['b', 'strong', 'i', 'em', 'u', 's', 'a', 'code', 'pre', 'blockquote'],
		ALLOWED_ATTR: ['href'],
		ALLOW_ARIA_ATTR: false,
		ALLOW_DATA_ATTR: false,
		ALLOWED_URI_REGEXP: /^(?:https?:\/\/|mailto:|tg:|\/(?![/\\]))/i
	});
	content.value.replaceChildren(fragment ?? props.body);
});
</script>

<template>
	<div
		ref="content"
		class="whitespace-pre-line [&_a[href]]:relative [&_a[href]]:text-primary [&_a[href]]:underline [&_a[href]]:underline-offset-4 [&_blockquote]:border-l-2 [&_blockquote]:pl-3 [&_pre]:whitespace-pre-wrap"
	/>
</template>
