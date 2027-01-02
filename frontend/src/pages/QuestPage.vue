<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { TabsContent, TabsList, TabsRoot, TabsTrigger } from 'reka-ui';
import { computed, proxyRefs } from 'vue';

import { getQuestOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import EmptyState from '../components/EmptyState.vue';
import QueryState from '../components/QueryState.vue';
import StaleDataNotice from '../components/StaleDataNotice.vue';
import QuestBadge from '../quest/QuestBadge.vue';
import QuestHistory from '../quest/QuestHistory.vue';
useTitle(m.document_title({ title: m.quest_title() }));
const { user } = storeToRefs(useSessionStore());
const query = proxyRefs(useQuery({ ...getQuestOptions(), refetchInterval: 30_000 }));
const view = useQueryView(query, m.quest_load_failed(), 'cached');
const tabs = {
	badge: m.quest_tab_badge(),
	leaders: m.quest_tab_leaderboard(),
	history: m.quest_tab_history()
};
const entries = computed(() => {
	const data = query.data;
	if (!data) return [];
	return data.ownEntry ? [...data.leaderboardEntries, data.ownEntry] : data.leaderboardEntries;
});
</script>
<template>
	<div class="mx-auto max-w-lg space-y-4">
		<h1 class="text-headline">{{ m.quest_title() }}</h1>
		<TabsRoot default-value="badge" class="space-y-4">
			<TabsList :aria-label="m.quest_tabs_label()" class="grid grid-cols-3 rounded-xl bg-muted p-1">
				<TabsTrigger
					v-for="(label, key) in tabs"
					:key="key"
					:value="key"
					class="min-h-11 rounded-lg text-sm font-medium data-[state=active]:bg-background data-[state=active]:text-primary"
					>{{ label }}</TabsTrigger
				>
			</TabsList>
			<TabsContent value="badge">
				<QuestBadge
					v-if="user"
					:user="user"
					:quest="query.data"
					:synced-at="view.kind === 'ready' && view.stale ? view.cachedAt : undefined"
				/>
				<QueryState v-if="view.kind === 'error'" :view="view" />
			</TabsContent>
			<TabsContent value="leaders" class="space-y-3">
				<QueryState :view="view">
					<template #offline
						><EmptyState :title="m.quest_offline_title()" :message="m.quest_offline_message()"
					/></template>
					<template #default="{ stale, cachedAt }">
						<StaleDataNotice
							v-if="stale"
							:cached-at="cachedAt"
							:message="m.quest_cached_notice()"
						/>
						<EmptyState v-if="!entries.length" :message="m.quest_leaderboard_empty()" />
						<ol v-else class="panel divide-y">
							<li
								v-for="{ rank, player } in entries"
								:key="player.id"
								:value="rank"
								class="menu-row"
								:class="{ 'bg-accent': player.id === user?.id }"
							>
								<strong>{{ rank }}</strong>
								<span class="min-w-0 flex-1 wrap-anywhere"
									>@{{ player.username }}
									<span v-if="player.id === user?.id" class="hint">{{
										m.quest_leaderboard_you()
									}}</span></span
								>
								<strong>{{ m.quest_points({ count: player.points }) }}</strong>
							</li>
						</ol>
					</template>
				</QueryState>
			</TabsContent>
			<TabsContent value="history"><QuestHistory /></TabsContent>
		</TabsRoot>
	</div>
</template>
