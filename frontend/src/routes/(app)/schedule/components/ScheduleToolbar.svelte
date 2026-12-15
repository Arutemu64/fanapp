<script lang="ts">
	import BellRing from '@lucide/svelte/icons/bell-ring';

	import type { useSearchInput } from '#lib/services/searchInput.svelte.js';

	import SearchInput from '#lib/components/SearchInput.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as ToggleGroup from '#lib/components/ui/toggle-group/index.js';
	import { m } from '#lib/paraglide/messages.js';

	interface Props {
		searchInput: ReturnType<typeof useSearchInput>;
		showOnlySubscribed: boolean;
		onScopeChange: (value: string) => void;
		resultsSummary: string;
		hasActiveFilters: boolean;
		onNotifications?: () => void;
	}

	let {
		searchInput,
		showOnlySubscribed,
		onScopeChange,
		resultsSummary,
		hasActiveFilters,
		onNotifications
	}: Props = $props();

	function getScope() {
		return showOnlySubscribed ? 'subscribed' : 'all';
	}
</script>

<div class="flex flex-col gap-3">
	<SearchInput
		bind:value={searchInput.value}
		name="schedule_search"
		label={m.schedule_search_label()}
		placeholder={m.schedule_search_placeholder()}
		oninput={searchInput.input}
		onclear={searchInput.clear}
	/>

	<div class="flex items-center justify-between gap-3">
		<ToggleGroup.Root
			type="single"
			variant="outline"
			size="sm"
			bind:value={getScope, onScopeChange}
			aria-label={m.schedule_filter_label()}
		>
			<ToggleGroup.Item value="all">{m.common_all()}</ToggleGroup.Item>
			<ToggleGroup.Item value="subscribed">{m.schedule_my_subscriptions()}</ToggleGroup.Item>
		</ToggleGroup.Root>

		<div class="flex items-center gap-2">
			<p
				class={['text-xs text-muted-foreground', !hasActiveFilters && 'sr-only']}
				aria-live="polite"
				role="status"
			>
				{resultsSummary}
			</p>
			{#if onNotifications}
				<Button
					variant="ghost"
					size="icon-sm"
					aria-label={m.schedule_notifications_button()}
					onclick={onNotifications}
				>
					<BellRing class="size-5" />
				</Button>
			{/if}
		</div>
	</div>
</div>
