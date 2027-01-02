<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { TabsContent, TabsList, TabsRoot, TabsTrigger } from 'reka-ui';
import { computed, proxyRefs } from 'vue';

import { getTcloudEventRolesOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { hasPermission } from '#lib/utils/permissions.js';

import QueryState from '../../components/QueryState.vue';
import SyncSources from '../sync/SyncSources.vue';
import EventRoles from './EventRoles.vue';
import IssueTickets from './IssueTickets.vue';
import TicketList from './TicketList.vue';
const { user } = storeToRefs(useSessionStore());
const manage = computed(() => hasPermission(user.value, 'tickets:manage'));
const query = proxyRefs(
	useQuery({ ...getTcloudEventRolesOptions(), enabled: manage, staleTime: 0 })
);
const view = useQueryView(query, m.tcloud_roles_load_failed(), 'cached');
const tabs = computed(() =>
	manage.value
		? {
				list: m.tickets_tab_list(),
				generate: m.tickets_tab_generate(),
				tcloud: m.tickets_source_tcloud()
			}
		: { tcloud: m.tickets_source_tcloud() }
);
</script>
<template>
	<p>{{ m.tool_tickets_intro() }}</p>
	<TabsRoot :key="String(manage)" :default-value="manage ? 'list' : 'tcloud'" class="space-y-4">
		<TabsList :aria-label="m.tickets_tabs_label()" class="flex flex-wrap rounded-xl bg-muted p-1">
			<TabsTrigger
				v-for="(label, key) in tabs"
				:key="key"
				:value="key"
				class="min-h-11 flex-1 rounded-lg px-2 text-sm font-medium data-[state=active]:bg-background data-[state=active]:text-primary"
				>{{ label }}</TabsTrigger
			>
		</TabsList>
		<TabsContent v-if="manage" value="list"><TicketList /></TabsContent>
		<TabsContent v-if="manage" value="generate"><IssueTickets /></TabsContent>
		<TabsContent value="tcloud" class="space-y-4">
			<SyncSources v-if="hasPermission(user, 'sync:run')" tickets />
			<template v-if="manage">
				<h2 class="text-section">{{ m.tcloud_roles_title() }}</h2>
				<QueryState v-slot="{ data }" :view="view">
					<p v-if="!data.available">{{ m.sync_not_configured() }}</p>
					<EventRoles :initial="data.eventRoles" />
				</QueryState>
			</template>
		</TabsContent>
	</TabsRoot>
</template>
