<script lang="ts">
	import Award from '@lucide/svelte/icons/award';
	import Users from '@lucide/svelte/icons/users';
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';
	import { SvelteMap } from 'svelte/reactivity';

	import type { VotingDashboardNominationDto } from '#lib/api/generated/index.js';

	import {
		getVotingDashboardQueryKey,
		listVotingNominationsQueryKey,
		updateNominationMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import { Badge } from '#lib/components/ui/badge/index.js';
	import { Switch } from '#lib/components/ui/switch/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';

	import ToolSection from '../../components/ToolSection.svelte';

	let { nominations }: { nominations: VotingDashboardNominationDto[] } = $props();
	const toastService = getToastService();
	const queryClient = useQueryClient();

	const votableMutation = createMutation(() => ({
		...updateNominationMutation(),
		onSuccess: () =>
			Promise.all([
				queryClient.invalidateQueries({ queryKey: getVotingDashboardQueryKey() }),
				queryClient.invalidateQueries({ queryKey: listVotingNominationsQueryKey() })
			])
	}));
	// Requested state per nomination ID, shown on the switch until the refetch lands.
	const pendingVotable = new SvelteMap<string, boolean>();

	async function setVotable(nominationId: string, isVotable: boolean) {
		pendingVotable.set(nominationId, isVotable);
		try {
			await votableMutation.mutateAsync({
				path: { nomination_id: nominationId },
				body: { is_votable: isVotable }
			});
		} catch (error) {
			toastService.error(error, m.voting_nomination_toggle_failed());
		} finally {
			pendingVotable.delete(nominationId);
		}
	}
</script>

<ToolSection title={m.voting_nominations_admin_title()} icon={Award}>
	{#if nominations.length > 0}
		<p class="text-sm leading-5 text-muted-foreground">
			{m.voting_nominations_admin_hint()}
		</p>
		<ul class="flex flex-col gap-3">
			{#each nominations as nomination (nomination.id)}
				{const switchId = $derived(`nomination-votable-${nomination.id}`)}
				<li class="border-b border-border pb-3 last:border-0 last:pb-0">
					<div class="flex min-h-11 items-center justify-between gap-3">
						<label for={switchId} class="text-sm font-medium text-foreground">
							{nomination.title}
						</label>
						<Switch
							id={switchId}
							bind:checked={
								() => pendingVotable.get(nomination.id) ?? nomination.is_votable,
								(isVotable: boolean) => void setVotable(nomination.id, isVotable)
							}
							disabled={pendingVotable.has(nomination.id)}
						/>
					</div>
					{#if nomination.leader}
						<div class="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1">
							<span class="text-sm text-muted-foreground">
								{nomination.leader.title}
							</span>
							<Badge>
								{m.voting_leader_votes({
									count: nomination.leader.votes_count,
									total: nomination.total_votes
								})}
							</Badge>
						</div>
					{:else}
						<p class="mt-1 text-xs text-muted-foreground">{m.voting_no_votes()}</p>
					{/if}
				</li>
			{/each}
		</ul>
	{:else}
		<EmptyState
			icon={Users}
			title={m.voting_no_nominations_title()}
			message={m.voting_no_nominations_message()}
		/>
	{/if}
</ToolSection>
