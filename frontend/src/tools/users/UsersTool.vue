<script setup lang="ts">
import { keepPreviousData, useInfiniteQuery } from '@tanstack/vue-query';
import { computed, proxyRefs } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import type { ListUsersResponse } from '#lib/api/generated/index.js';

import { listUsersInfiniteOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { useSearchInput } from '#lib/composables/useSearchInput.js';
import { USER_ROLES, USERS_PAGE_SIZE } from '#lib/constants/users.js';
import { m } from '#lib/paraglide/messages.js';
import { getAvatarDataUri } from '#lib/utils/avatar.js';
import { queryGetter } from '#lib/utils/queryParams.js';
import { getRoleLabel } from '#lib/utils/users.js';

import QueryState from '../../components/QueryState.vue';
import SearchInput from '../../components/SearchInput.vue';
import PagedList from '../PagedList.vue';
import { buildUserFiltersQuery, parseUserFilters, type UserFilters } from './userFilters.js';
const route = useRoute();
const router = useRouter();
const filters = computed(() => parseUserFilters(queryGetter(route.query)));
const hasFilters = computed(() => Boolean(buildUserFiltersQuery(filters.value)));
function apply(changes: Partial<UserFilters>) {
	void router.replace('/tools/users' + buildUserFiltersQuery({ ...filters.value, ...changes }));
}
const { search: draft, reset: resetSearch } = useSearchInput(
	() => filters.value.search,
	(search) => apply({ search })
);
const role = computed({
	get: () => filters.value.role,
	set: (nextRole) => apply({ role: nextRole })
});
const ticket = computed({
	get: () => filters.value.hasTicket,
	set: (hasTicket) => apply({ hasTicket })
});
function reset() {
	resetSearch();
	void router.replace('/tools/users');
}
const query = proxyRefs(
	useInfiniteQuery(
		computed(() => {
			const { search, role: selectedRole, hasTicket } = filters.value;
			return {
				...listUsersInfiniteOptions({
					query: {
						limit: USERS_PAGE_SIZE,
						q: search || undefined,
						role: selectedRole ?? undefined,
						hasTicket: hasTicket ?? undefined
					}
				}),
				...pagination<ListUsersResponse>(),
				placeholderData: keepPreviousData
			};
		})
	)
);
const view = useQueryView(query, m.users_load_failed());
const users = computed(() => query.data?.pages.flatMap((page) => page.users) ?? []);
</script>
<template>
	<p>{{ m.users_description() }}</p>
	<SearchInput
		v-model="draft"
		:label="m.users_search_label()"
		:placeholder="m.users_search_placeholder()"
	/>
	<div class="grid grid-cols-2 gap-2">
		<select v-model="role" class="field" :aria-label="m.common_role()">
			<option :value="null">{{ m.users_filter_role_all() }}</option>
			<option v-for="r in USER_ROLES" :key="r" :value="r">{{ getRoleLabel(r) }}</option>
		</select>
		<select v-model="ticket" class="field" :aria-label="m.ticket_title()">
			<option :value="null">{{ m.users_filter_ticket_any() }}</option>
			<option :value="true">{{ m.users_filter_with_ticket() }}</option>
			<option :value="false">{{ m.users_filter_without_ticket() }}</option>
		</select>
	</div>
	<QueryState :view="view">
		<div class="flex items-center justify-between">
			<p class="hint" role="status">
				{{ m.users_count({ count: query.data?.pages[0]?.total ?? 0 }) }}
			</p>
			<button v-if="hasFilters" type="button" class="quiet" @click="reset">
				{{ m.common_reset() }}
			</button>
		</div>
		<p v-if="!users.length">
			{{ hasFilters ? m.users_empty_filtered() : m.users_empty() }}
		</p>
		<PagedList v-else :query="query" :error-message="m.users_load_failed()">
			<li v-for="user in users" :key="user.id">
				<RouterLink
					:to="{ name: 'staff-user', params: { id: user.id } }"
					class="menu-row hover:bg-accent"
				>
					<img
						alt=""
						:src="getAvatarDataUri(user.avatarSeed)"
						class="size-10 rounded-full bg-muted"
					/>
					<div class="min-w-0 flex-1">
						<strong>{{ user.username }}</strong>
						<p class="hint">{{ user.ticketBarcode ?? user.email ?? m.user_row_no_contacts() }}</p>
					</div>
					<span class="hint">{{ getRoleLabel(user.role) }}</span>
				</RouterLink>
			</li>
		</PagedList>
	</QueryState>
</template>
