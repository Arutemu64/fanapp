<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { shallowRef } from 'vue';

import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { canAwardQuest, canManageQuest } from '#lib/utils/permissions.js';

import type { AwardTarget } from './awardTarget.js';

import AwardForm from './AwardForm.vue';
import AwardsFeed from './AwardsFeed.vue';
import PlayerPicker from './PlayerPicker.vue';
const { user } = storeToRefs(useSessionStore());
const { data: config } = useQuery(getPublicConfigOptions());
const player = shallowRef<AwardTarget>();
const amount = shallowRef('');
const message = shallowRef('');
const returned = shallowRef(false);
function done() {
	player.value = undefined;
	returned.value = true;
}
</script>

<template>
	<section v-if="canAwardQuest(user) && config" class="form-stack">
		<p>{{ m.tool_quest_description() }}</p>
		<AwardForm
			v-if="player"
			v-model:amount="amount"
			v-model:message="message"
			:player="player"
			:max="config.questMaxAward"
			@done="done"
		/>
		<PlayerPicker v-else :returned="returned" @pick="player = $event" />
	</section>
	<h2 class="text-section">
		{{ canManageQuest(user) ? m.quest_tool_history_all_title() : m.quest_tool_history_title() }}
	</h2>
	<AwardsFeed :show-awarder="canManageQuest(user)" />
</template>
