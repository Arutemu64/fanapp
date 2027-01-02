<script setup lang="ts">
import { m } from '#lib/paraglide/messages.js';

const blocks = [4, 3].map((rowCount) => Array.from({ length: rowCount }, (_, i) => i));
</script>

<template>
	<div class="flex flex-col gap-4" role="status" aria-live="polite">
		<span class="sr-only">{{ m.schedule_loading() }}</span>

		<div class="flex flex-col gap-3">
			<div class="h-11 w-full animate-pulse rounded-xl bg-muted" />
			<div class="h-10 w-44 animate-pulse rounded-xl bg-muted" />
		</div>

		<div class="flex flex-col gap-6">
			<section v-for="(rows, blockIndex) in blocks" :key="blockIndex" class="flex flex-col gap-2">
				<div class="flex min-h-11 items-center justify-between gap-3 px-1">
					<div class="h-4 w-24 animate-pulse rounded-full bg-muted" />
					<div class="h-3 w-4 animate-pulse rounded-full bg-muted" />
				</div>

				<div class="divide-y divide-border overflow-clip rounded-xl border bg-card">
					<div
						v-for="rowIndex in rows"
						:key="rowIndex"
						class="flex items-start gap-3 px-3 py-4 sm:px-4"
					>
						<div class="size-12 shrink-0 animate-pulse rounded-lg bg-muted" />
						<div class="flex min-w-0 flex-1 flex-col gap-2 pt-1">
							<div class="h-3.5 w-3/4 animate-pulse rounded-full bg-muted" />
							<div class="h-3 w-1/2 animate-pulse rounded-full bg-muted" />
						</div>
						<div class="size-11 shrink-0 animate-pulse rounded-lg bg-muted" />
					</div>
				</div>
			</section>
		</div>
	</div>
</template>
