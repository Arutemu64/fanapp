<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { TabsContent, TabsList, TabsRoot, TabsTrigger } from 'reka-ui';
import { proxyRefs } from 'vue';

import { getScheduleSettingsOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import QueryState from '../../components/QueryState.vue';
import ImportForm from './ImportForm.vue';
import TimingsForm from './TimingsForm.vue';
const query = proxyRefs(useQuery({ ...getScheduleSettingsOptions(), staleTime: 0, gcTime: 0 }));
const view = useQueryView(query, m.schedule_timings_load_failed(), 'cached');
const tabs = { import: m.schedule_tool_tab_import(), timings: m.schedule_tool_tab_timings() };
</script>
<template>
	<p>{{ m.tool_schedule_intro() }}</p>
	<TabsRoot default-value="import" class="space-y-4">
		<TabsList :aria-label="m.schedule_tool_tabs_label()" class="flex rounded-xl bg-muted p-1">
			<TabsTrigger
				v-for="(label, key) in tabs"
				:key="key"
				:value="key"
				class="min-h-11 flex-1 rounded-lg px-2 text-sm font-medium data-[state=active]:bg-background data-[state=active]:text-primary"
				>{{ label }}</TabsTrigger
			>
		</TabsList>
		<TabsContent value="import"><ImportForm /></TabsContent>
		<TabsContent value="timings"
			><QueryState v-slot="{ data }" :view="view"><TimingsForm :initial="data" /></QueryState
		></TabsContent>
	</TabsRoot>
</template>
