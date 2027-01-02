<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed } from 'vue';
import { toast } from 'vue-sonner';

import type { VotingDashboardNominationResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getVotingDashboardQueryKey,
	listVotingNominationsQueryKey,
	updateNominationMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';

import SwitchRow from '../../components/ui/SwitchRow.vue';
const { nomination } = defineProps<{ nomination: VotingDashboardNominationResponse }>();
const client = useQueryClient();
const { mutate, isPending, variables } = useMutation({
	...updateNominationMutation(),
	onSuccess: () =>
		Promise.all([
			client.invalidateQueries({ queryKey: getVotingDashboardQueryKey() }),
			client.invalidateQueries({ queryKey: listVotingNominationsQueryKey() })
		]),
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.voting_nomination_toggle_failed())
});
const leader = computed(() => {
	if (!nomination.leader) return m.voting_no_votes();
	const votes = m.voting_leader_votes({
		count: nomination.leader.votesCount,
		total: nomination.totalVotes
	});
	return nomination.leader.title + ' · ' + votes;
});
function toggle(isVotable: boolean) {
	mutate({ path: { nominationId: nomination.id }, body: { isVotable } });
}
</script>

<template>
	<SwitchRow
		:title="nomination.title"
		:description="leader"
		:checked="isPending ? !!variables?.body.isVotable : nomination.isVotable"
		:disabled="isPending"
		@change="toggle"
	/>
</template>
