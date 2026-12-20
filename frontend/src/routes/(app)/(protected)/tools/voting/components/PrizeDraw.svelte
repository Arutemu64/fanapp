<script lang="ts">
	import Award from '@lucide/svelte/icons/award';
	import Gift from '@lucide/svelte/icons/gift';
	import Users from '@lucide/svelte/icons/users';
	import { createMutation } from '@tanstack/svelte-query';

	import type { GetVotingDashboardResponse, UserBaseResponse } from '#lib/api/generated/index.js';

	import { getApiErrorDetail } from '#lib/api/errors.js';
	import { drawVotingContestWinnerMutation } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import FormError from '#lib/components/FormError.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';

	import ToolSection from '../../components/ToolSection.svelte';

	let { dashboard }: { dashboard: Pick<GetVotingDashboardResponse, 'contestPoolSize'> } = $props();

	// Writable derived: a draw reports a fresher pool size until the next refetch.
	let poolSize = $derived(dashboard.contestPoolSize);
	const drawMutation = createMutation(() => drawVotingContestWinnerMutation());
	let winner = $state<UserBaseResponse | null>(null);
	let hasDrawn = $state(false);
	let drawError = $state('');

	let canDraw = $derived(poolSize > 0);

	function handleDraw() {
		drawError = '';
		drawMutation.mutate(
			{},
			{
				onSuccess: (result) => {
					poolSize = result.poolSize;
					winner = result.winner;
					hasDrawn = true;
				},
				onError: (error) => {
					drawError = getApiErrorDetail(error) ?? m.voting_draw_failed();
				}
			}
		);
	}
</script>

<ToolSection title={m.voting_draw_title()} icon={Gift}>
	<p class="text-sm leading-5 text-muted-foreground">
		{m.voting_draw_hint()}
	</p>

	<div class="flex items-center gap-2 text-sm text-muted-foreground">
		<Users class="size-4" aria-hidden="true" />
		<span>
			{m.voting_draw_pool({ count: poolSize })}
		</span>
	</div>

	<FormError message={drawError} />

	{#if hasDrawn}
		<div aria-live="polite" role="status">
			{#if winner}
				<div class="flex items-center gap-3 rounded-xl bg-primary/10 p-3">
					<Award class="size-6 shrink-0 text-primary" aria-hidden="true" />
					<div class="min-w-0">
						<p class="text-xs text-muted-foreground">{m.voting_winner()}</p>
						<p class="text-base font-semibold wrap-anywhere text-foreground">
							{winner.username}
						</p>
					</div>
				</div>
			{:else}
				<p class="text-sm text-muted-foreground">
					{m.voting_draw_empty()}
				</p>
			{/if}
		</div>
	{/if}

	<Button
		type="button"
		class="w-full sm:w-auto"
		disabled={drawMutation.isPending || !canDraw}
		onclick={handleDraw}
	>
		{#if drawMutation.isPending}
			<Spinner data-icon="inline-start" />
			{m.voting_drawing()}
		{:else}
			{hasDrawn ? m.voting_draw_again() : m.voting_draw_action()}
		{/if}
	</Button>
	{#if !canDraw}
		<p class="text-xs text-muted-foreground">
			{m.voting_draw_disabled_hint()}
		</p>
	{/if}
</ToolSection>
