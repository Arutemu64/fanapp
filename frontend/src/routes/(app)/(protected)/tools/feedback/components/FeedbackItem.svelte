<script lang="ts">
	import User from '@lucide/svelte/icons/user';

	import type { FeedbackResponse } from '#lib/api/generated/index.js';

	import { formatRelativeTime } from '#lib/utils/formatters.js';

	interface Props {
		feedback: FeedbackResponse;
	}

	let { feedback }: Props = $props();

	let submittedAt = $derived(formatRelativeTime(feedback.createdAt));
</script>

<article class="p-4">
	<div class="mb-2 flex items-center gap-2 text-sm text-muted-foreground">
		<User class="size-4 shrink-0" aria-hidden="true" />
		<span class="min-w-0 font-semibold wrap-anywhere text-foreground">
			{feedback.user.username}
		</span>
		<span aria-hidden="true">·</span>
		<span class="shrink-0">{submittedAt}</span>
	</div>
	<p class="text-body whitespace-pre-line text-foreground">{feedback.text}</p>
</article>
