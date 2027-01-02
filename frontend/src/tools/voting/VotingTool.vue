<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { proxyRefs } from 'vue';

import { getVotingDashboardOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import QueryState from '../../components/QueryState.vue';
import EventTimeEditor from '../EventTimeEditor.vue';
import NominationSwitch from './NominationSwitch.vue';
import PrizeDraw from './PrizeDraw.vue';
import VotingPeriod from './VotingPeriod.vue';
const query = proxyRefs(useQuery({ ...getVotingDashboardOptions(), staleTime: 0, gcTime: 0 }));
const view = useQueryView(query, m.voting_dashboard_load_failed(), 'cached');
</script>
<template>
	<p>{{ m.voting_admin_description() }}</p>
	<QueryState v-slot="{ data }" :view="view">
		<EventTimeEditor v-slot="{ zone }">
			<VotingPeriod :zone="zone" :start="data.votingStartsAt" :end="data.votingEndsAt" />
		</EventTimeEditor>
		<PrizeDraw :size="data.contestPoolSize" />
		<section class="space-y-3">
			<h2 class="text-section">{{ m.voting_nominations_admin_title() }}</h2>
			<p class="hint">{{ m.voting_nominations_admin_hint() }}</p>
			<div v-if="data.nominations.length" class="panel divide-y">
				<NominationSwitch
					v-for="nomination in data.nominations"
					:key="nomination.id"
					:nomination="nomination"
				/>
			</div>
			<p v-else>{{ m.voting_no_nominations_message() }}</p>
		</section>
	</QueryState>
</template>
