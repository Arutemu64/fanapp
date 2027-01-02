<script setup lang="ts">
import { useInfiniteQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed, proxyRefs, shallowRef } from 'vue';

import type { ListTicketsResponse } from '#lib/api/generated/index.js';

import { listTicketsInfiniteOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { useSearchInput } from '#lib/composables/useSearchInput.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { formatFestivalDateTime } from '#lib/utils/formatters.js';
import { hasPermission } from '#lib/utils/permissions.js';
import { getRoleLabel } from '#lib/utils/users.js';

import QueryState from '../../components/QueryState.vue';
import SearchInput from '../../components/SearchInput.vue';
import PagedList from '../PagedList.vue';
const { user } = storeToRefs(useSessionStore());
const search = shallowRef('');
const { search: draft } = useSearchInput(
	() => search.value,
	(q) => (search.value = q.trim())
);
const query = proxyRefs(
	useInfiniteQuery(
		computed(() => ({
			...listTicketsInfiniteOptions({ query: { limit: 20, q: search.value || undefined } }),
			...pagination<ListTicketsResponse>()
		}))
	)
);
const view = useQueryView(query, m.tickets_load_failed());
const tickets = computed(() => query.data?.pages.flatMap((page) => page.tickets) ?? []);
</script>
<template>
	<div class="space-y-3">
		<SearchInput
			v-model="draft"
			:label="m.tickets_search_label()"
			:placeholder="m.tickets_search_placeholder()"
		/>
		<QueryState :view="view">
			<p class="hint" role="status">
				{{ m.tickets_count({ count: query.data?.pages[0]?.total ?? 0 }) }}
			</p>
			<p v-if="!tickets.length">{{ search ? m.tickets_empty_filtered() : m.tickets_empty() }}</p>
			<PagedList v-else :query="query" :error-message="m.tickets_load_failed()">
				<li v-for="ticket in tickets" :key="ticket.id" class="space-y-1 p-4">
					<div class="flex flex-wrap justify-between gap-2">
						<strong class="font-mono">{{ ticket.barcode }}</strong><span>{{
							getRoleLabel(ticket.role)
						}}</span>
					</div>
					<strong v-if="ticket.revokedAt" class="mr-2 text-destructive">{{
						m.tickets_revoked()
					}}</strong>
					<RouterLink
						v-if="ticket.usedBy && hasPermission(user, 'users:read')"
						:to="{ name: 'staff-user', params: { id: ticket.usedBy.id } }"
						class="quiet px-0"
						>@{{ ticket.usedBy.username }}</RouterLink
					>
					<span v-else>{{ ticket.usedBy?.username ?? m.tickets_not_linked() }}</span>
					<p class="hint">
						{{ ticket.fromTicketscloud ? m.tickets_source_tcloud() : m.tickets_source_generated() }}
						· {{ formatFestivalDateTime(ticket.createdAt) }}
					</p>
				</li>
			</PagedList>
		</QueryState>
	</div>
</template>
