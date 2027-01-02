<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { proxyRefs } from 'vue';

import { getVotingNominationOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useHeaderTitle } from '#lib/composables/useHeaderTitle.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import QueryState from '../components/QueryState.vue';
import BallotList from '../voting/BallotList.vue';
import { useVotingStatus } from '../voting/useVotingStatus';
import VotingStatus from '../voting/VotingStatus.vue';
const props = defineProps<{ nominationCode: string }>();
const { status, canVote } = useVotingStatus();
const query = proxyRefs(
	useQuery(() => getVotingNominationOptions({ path: { nominationCode: props.nominationCode } }))
);
const view = useQueryView(query, m.voting_nomination_load_failed(), 'live');
useHeaderTitle(() => (view.value.kind === 'ready' ? view.value.data.title : m.nav_voting()));
useTitle(() =>
	m.document_title({
		title:
			view.value.kind === 'ready' ? view.value.data.title + ' · ' + m.nav_voting() : m.nav_voting()
	})
);
</script>
<template>
	<QueryState v-slot="{ data }" :view="view">
		<div class="mx-auto max-w-2xl space-y-4">
			<a
				v-if="data.worksUrl && /^https?:\/\//i.test(data.worksUrl)"
				class="secondary"
				:href="data.worksUrl"
				rel="noopener noreferrer"
				target="_blank"
				>{{ m.voting_see_works() }}</a
			>
			<VotingStatus :state="status" />
			<BallotList :key="nominationCode" :nomination="data" :can-vote="canVote" />
		</div>
	</QueryState>
</template>
