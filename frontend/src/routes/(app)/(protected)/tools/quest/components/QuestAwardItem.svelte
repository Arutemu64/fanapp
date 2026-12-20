<script lang="ts">
	import type { QuestAwardItemResponse } from '#lib/api/generated/index.js';

	import { Badge } from '#lib/components/ui/badge/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import Username from '#lib/components/Username.svelte';
	import { m } from '#lib/paraglide/messages.js';
	import { formatRelativeTime } from '#lib/utils/formatters.js';
	import { offlineWriteGate } from '#lib/utils/offlineAction.js';

	interface Props {
		award: QuestAwardItemResponse;
		showAwarder: boolean;
		cancelling: boolean;
		onCancel: (award: QuestAwardItemResponse) => void;
	}

	let { award, showAwarder, cancelling, onCancel }: Props = $props();

	const offlineGate = offlineWriteGate();

	let points = $derived(m.quest_points({ count: award.amount }));
	let cancelled = $derived(award.cancelledAt !== null);
</script>

<li class="flex items-start gap-3 p-3 sm:px-4">
	<div class="min-w-0 flex-1">
		<p class={['text-base text-foreground', cancelled && 'text-muted-foreground line-through']}>
			<span class="font-semibold tabular-nums">+{points}</span>
			<Username username={award.user.username} />
		</p>
		<p class="text-sm wrap-break-word text-muted-foreground">{award.message}</p>
		<p class="text-xs text-muted-foreground">
			{formatRelativeTime(award.createdAt)}
			{#if showAwarder && award.awardedBy}
				· {m.quest_tool_awarded_by({ username: award.awardedBy.username })}
			{/if}
		</p>
	</div>
	{#if cancelled}
		<Badge variant="secondary">{m.quest_tool_cancelled_badge()}</Badge>
	{:else if award.canCancel}
		<Button
			type="button"
			variant="outline"
			size="sm"
			disabled={cancelling}
			aria-disabled={offlineGate.blocked}
			onclick={offlineGate.guard(() => onCancel(award))}
		>
			{m.quest_tool_cancel()}
		</Button>
	{/if}
</li>
