import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed, type MaybeRefOrGetter, toValue } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	addVoteMutation,
	cancelVoteMutation,
	getVotingNominationQueryKey,
	listVotingNominationsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';

export function useBallot(
	nominationCode: MaybeRefOrGetter<string>,
	canVote: MaybeRefOrGetter<boolean>
) {
	const queries = useQueryClient();
	async function refresh() {
		void queries.invalidateQueries({ queryKey: listVotingNominationsQueryKey() });
		await queries.invalidateQueries({
			queryKey: getVotingNominationQueryKey({ path: { nominationCode: toValue(nominationCode) } })
		});
	}
	const onlineOnly = { retry: false, networkMode: 'always' } as const;
	const add = useMutation({ ...addVoteMutation(), ...onlineOnly, onSuccess: refresh });
	const cancel = useMutation({ ...cancelVoteMutation(), ...onlineOnly, onSuccess: refresh });
	const pending = computed(() => add.isPending.value || cancel.isPending.value);
	const pendingId = computed(() =>
		add.isPending.value ? add.variables.value?.body.participantId : undefined
	);
	function failed(error: unknown) {
		toast.error(getApiErrorDetail(error) ?? m.error_state_unexpected());
	}
	function vote(participantId: string) {
		if (!toValue(canVote) || pending.value) return;
		add.mutate(
			{ body: { participantId } },
			{
				onSuccess: () => {
					trackEvent('vote');
					toast.success(m.voting_vote_counted());
				},
				onError: failed
			}
		);
	}
	function revoke(voteId: string) {
		if (!toValue(canVote) || pending.value) return;
		cancel.mutate(
			{ path: { voteId } },
			{
				onSuccess: () => {
					trackEvent('vote-cancel');
					toast.success(m.voting_vote_cancelled());
				},
				onError: failed
			}
		);
	}
	return { pending, pendingId, vote, revoke };
}
