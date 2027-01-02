<script setup lang="ts">
import { BellRing } from '@lucide/vue';
import { RadioGroupItem, RadioGroupRoot } from 'reka-ui';
import { computed } from 'vue';

import { m } from '#lib/paraglide/messages.js';

import SearchInput from '../components/SearchInput.vue';

const search = defineModel<string>('search', { required: true });

const {
	showOnlySubscribed,
	resultsSummary,
	hasActiveFilters,
	showNotifications = false
} = defineProps<{
	showOnlySubscribed: boolean;
	resultsSummary: string;
	hasActiveFilters: boolean;
	showNotifications?: boolean;
}>();

const emit = defineEmits<{
	scopeChange: [value: string];
	notifications: [];
}>();

const scope = computed(() => (showOnlySubscribed ? 'subscribed' : 'all'));

function handleScope(value: unknown) {
	if (typeof value === 'string') emit('scopeChange', value);
}
</script>

<template>
	<div class="flex flex-col gap-3">
		<SearchInput
			v-model="search"
			name="schedule_search"
			:label="m.schedule_search_label()"
			:placeholder="m.schedule_search_placeholder()"
		/>

		<div class="flex items-center justify-between gap-3">
			<RadioGroupRoot
				:model-value="scope"
				:aria-label="m.schedule_filter_label()"
				class="inline-flex rounded-xl border bg-card p-1"
				@update:model-value="handleScope"
			>
				<RadioGroupItem
					value="all"
					class="min-h-10 rounded-lg px-3 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none data-[state=checked]:bg-primary/12 data-[state=checked]:font-semibold data-[state=checked]:text-primary-800 data-[state=unchecked]:text-muted-foreground data-[state=unchecked]:hover:bg-accent dark:data-[state=checked]:bg-primary/20 dark:data-[state=checked]:text-primary-300"
				>
					{{ m.common_all() }}
				</RadioGroupItem>
				<RadioGroupItem
					value="subscribed"
					class="min-h-10 rounded-lg px-3 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none data-[state=checked]:bg-primary/12 data-[state=checked]:font-semibold data-[state=checked]:text-primary-800 data-[state=unchecked]:text-muted-foreground data-[state=unchecked]:hover:bg-accent dark:data-[state=checked]:bg-primary/20 dark:data-[state=checked]:text-primary-300"
				>
					{{ m.schedule_my_subscriptions() }}
				</RadioGroupItem>
			</RadioGroupRoot>

			<div class="flex items-center gap-2">
				<p
					class="text-xs text-muted-foreground"
					:class="{ 'sr-only': !hasActiveFilters }"
					aria-live="polite"
					role="status"
				>
					{{ resultsSummary }}
				</p>
				<button
					v-if="showNotifications"
					type="button"
					:aria-label="m.schedule_notifications_button()"
					class="grid size-11 place-items-center rounded-full text-muted-foreground hover:bg-accent hover:text-foreground"
					@click="emit('notifications')"
				>
					<BellRing class="size-5" aria-hidden="true" />
				</button>
			</div>
		</div>
	</div>
</template>
