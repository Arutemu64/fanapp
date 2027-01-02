<script setup lang="ts">
import { ArrowRight } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { proxyRefs } from 'vue';

import { listVotingNominationsOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import EmptyState from '../components/EmptyState.vue';
import QueryState from '../components/QueryState.vue';
import { useVotingStatus } from '../voting/useVotingStatus';
import VotingStatus from '../voting/VotingStatus.vue';
useTitle(m.document_title({ title: m.nav_voting() }));
const { status } = useVotingStatus();
const query = proxyRefs(useQuery(listVotingNominationsOptions()));
const view = useQueryView(query, m.voting_nominations_load_failed(), 'live');
</script>
<template>
	<QueryState v-slot="{ data }" :view="view">
		<div class="space-y-4">
			<VotingStatus :state="status" />
			<EmptyState v-if="!data.nominations.length" :message="m.voting_nominations_empty()" />
			<div v-else class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
				<article
					v-for="item in data.nominations"
					:key="item.id"
					class="panel relative flex flex-col gap-3 p-4 hover:bg-accent"
				>
					<div class="flex flex-wrap justify-between gap-2 text-sm">
						<span class="hint">{{
							m.participants_count({ count: item.participantsCount })
						}}</span><span v-if="item.userVote" class="text-success">{{
							m.voting_vote_counted()
						}}</span>
					</div>
					<h2 class="flex-1 font-bold wrap-anywhere">
						<RouterLink
							:to="{ name: 'nomination', params: { nominationCode: item.code } }"
							class="after:absolute after:inset-0"
							>{{ item.title }}</RouterLink
						>
					</h2>
					<p class="flex items-center justify-end gap-2 border-t pt-3 text-sm text-primary">
						{{ item.userVote ? m.common_go() : m.voting_action()
						}}<ArrowRight class="size-4" aria-hidden="true" />
					</p>
				</article>
			</div>
		</div>
	</QueryState>
</template>
