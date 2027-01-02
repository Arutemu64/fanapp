<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { proxyRefs } from 'vue';

import { getSettingsOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import QueryState from '../../components/QueryState.vue';
import EventTimeEditor from '../EventTimeEditor.vue';
import SettingsForm from './SettingsForm.vue';
const query = proxyRefs(useQuery({ ...getSettingsOptions(), staleTime: 0, gcTime: 0 }));
const view = useQueryView(query, m.settings_load_failed(), 'cached');
</script>
<template>
	<p>{{ m.settings_description() }}</p>
	<EventTimeEditor v-slot="{ zone }">
		<QueryState v-slot="{ data }" :view="view"
			><SettingsForm :initial="data" :zone="zone"
		/></QueryState>
	</EventTimeEditor>
</template>
