<script setup lang="ts">
import { computed, shallowRef } from 'vue';

import type {
	GetVotingNominationResponse,
	ParticipantFullResponse
} from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
import { createSearchIndex } from '#lib/utils/search.js';

import EmptyState from '../components/EmptyState.vue';
import NumberBadge from '../components/NumberBadge.vue';
import SearchInput from '../components/SearchInput.vue';
import { useBallot } from './useBallot';
const { nomination, canVote } = defineProps<{
	nomination: GetVotingNominationResponse;
	canVote: boolean;
}>();
const search = shallowRef('');
const participants = computed(() => nomination.participants);
const index = computed(() =>
	createSearchIndex(participants.value, (p) => [p.title, p.votingNumber])
);
const filtered = computed(() => index.value.filter(search.value));
const choice = computed(() => participants.value.find((p) => p.userVote));
const { pending, pendingId, vote, revoke } = useBallot(
	() => nomination.code,
	() => canVote
);
function count(item: ParticipantFullResponse) {
	return item.votesCount + (pendingId.value === item.id && !item.userVote ? 1 : 0);
}
</script>

<template>
	<div v-if="choice?.userVote" class="panel flex flex-wrap items-center justify-between gap-3 p-4">
		<div class="min-w-0 flex-1 wrap-anywhere">
			<h2 class="hint">{{ m.voting_your_choice() }}</h2>
			<strong>{{ choice.title }}</strong>
		</div>
		<button
			v-if="canVote"
			type="button"
			class="secondary"
			:disabled="pending"
			@click="revoke(choice.userVote.id)"
		>
			{{ m.voting_cancel_vote() }}
		</button>
	</div>
	<p v-else-if="canVote" class="hint">{{ m.voting_pick_participant() }}</p>
	<SearchInput
		v-model="search"
		:label="m.voting_participants_search_label()"
		:placeholder="m.voting_participants_search_placeholder()"
	/>
	<p v-if="participants.length" role="status" class="hint" :class="{ 'sr-only': !search.trim() }">
		{{
			filtered.length === participants.length
				? m.voting_total_participants({ count: participants.length })
				: m.results_shown_of({ count: filtered.length, total: participants.length })
		}}
	</p>
	<ul v-if="filtered.length" class="panel divide-y overflow-hidden">
		<li
			v-for="item in filtered"
			:key="item.id"
			class="flex flex-wrap items-start gap-3 p-3"
			:class="{ 'bg-accent': item.userVote }"
		>
			<NumberBadge
				v-if="item.votingNumber"
				:number="item.votingNumber"
				:highlighted="!!item.userVote"
			/>
			<div class="min-w-24 flex-1 space-y-1">
				<h2 class="font-semibold wrap-anywhere">{{ item.title }}</h2>
				<p v-if="item.userVote" class="text-sm text-success">{{ m.voting_your_vote() }}</p>
				<p class="hint" aria-live="polite">{{ m.votes_count({ count: count(item) }) }}</p>
			</div>
			<button
				v-if="!choice"
				type="button"
				class="secondary text-sm"
				:disabled="pending || !canVote"
				:aria-label="m.voting_vote_for({ title: item.title })"
				@click="vote(item.id)"
			>
				{{ m.voting_action() }}
			</button>
		</li>
	</ul>
	<EmptyState
		v-else-if="search.trim()"
		:title="m.common_nothing_found()"
		:message="m.voting_try_other_query()"
	/>
	<EmptyState
		v-else
		:title="m.voting_participants_empty_title()"
		:message="m.voting_participants_empty_message()"
	/>
</template>
