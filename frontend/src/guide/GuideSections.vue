<script setup lang="ts">
import { Ticket } from '@lucide/vue';
import { RouterLink } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';

import { articles } from './articles';
import GuideCard from './GuideCard.vue';

defineProps<{ showTickets: boolean }>();
const cardClass =
	'grid grid-cols-[auto_minmax(0,1fr)_auto] items-center gap-2 rounded-2xl border bg-card p-3 hover:bg-accent';
const sections = [
	{ id: 'important', title: m.guide_important_heading },
	{ id: 'activities', title: m.guide_activities_heading }
].map((section) => ({
	...section,
	items: articles.filter((article) => article.section === section.id)
}));
</script>

<template>
	<section
		v-for="section in sections"
		:key="section.id"
		:aria-labelledby="section.id"
		class="flex flex-col gap-3"
	>
		<h2 :id="section.id" class="px-1 text-section">{{ section.title() }}</h2>
		<div
			class="grid gap-2"
			:class="{
				'min-[22rem]:grid-cols-2': section.items.length > 1 || showTickets,
				'xl:grid-cols-3': section.id === 'activities'
			}"
		>
			<RouterLink
				v-for="item in section.items"
				:key="item.slug"
				:to="{ name: 'guide', params: { slug: item.slug } }"
				:class="cardClass"
			>
				<GuideCard :icon="item.icon" :title="item.title" :description="item.description" />
			</RouterLink>
			<a
				v-if="showTickets && section.id === 'important'"
				href="https://fancom.info/pages/Tickets"
				target="_blank"
				rel="external noopener noreferrer"
				:class="cardClass"
				@click="trackEvent('outbound-link', { target: 'tickets' })"
			>
				<GuideCard
					:icon="Ticket"
					:title="m.guide_tickets()"
					:description="m.guide_tickets_description()"
					external
				/>
			</a>
		</div>
	</section>
</template>
