<script lang="ts">
	import * as Field from '#lib/components/ui/field/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { Switch } from '#lib/components/ui/switch/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { eventTimeZone } from '#lib/utils/eventZone.svelte.js';

	import type { SettingsForm } from '../settingsForm.svelte.js';

	import ToolSection from '../../components/ToolSection.svelte';

	let { form, disabled }: { form: SettingsForm; disabled: boolean } = $props();
</script>

<ToolSection title={m.settings_festival_section()}>
	<Field.FieldGroup class="gap-4">
		<Field.Field data-invalid={form.errors.festivalStart ? true : undefined}>
			<Field.FieldLabel for="festival-start">{m.settings_start_label()}</Field.FieldLabel>
			<Input
				id="festival-start"
				name="festivalStartsAt"
				type="datetime-local"
				autocomplete="off"
				bind:value={form.festivalStart}
				{disabled}
				oninput={() => form.edit('festivalStart')}
				onblur={() => form.touch('festivalStart')}
				aria-invalid={form.errors.festivalStart ? true : undefined}
			/>
			{#if form.errors.festivalStart}
				<Field.FieldError>{form.errors.festivalStart}</Field.FieldError>
			{:else}
				<Field.FieldDescription>
					{m.settings_start_hint({ zone: eventTimeZone() ?? '' })}
				</Field.FieldDescription>
			{/if}
		</Field.Field>

		<Field.Field data-invalid={form.errors.festivalEnd ? true : undefined}>
			<Field.FieldLabel for="festival-end">{m.settings_end_label()}</Field.FieldLabel>
			<Input
				id="festival-end"
				name="festivalEndsAt"
				type="datetime-local"
				autocomplete="off"
				bind:value={form.festivalEnd}
				{disabled}
				oninput={() => form.edit('festivalEnd')}
				onblur={() => form.touch('festivalEnd')}
				aria-invalid={form.errors.festivalEnd ? true : undefined}
			/>
			{#if form.errors.festivalEnd}
				<Field.FieldError>{form.errors.festivalEnd}</Field.FieldError>
			{:else}
				<Field.FieldDescription>
					{m.settings_end_hint()}
				</Field.FieldDescription>
			{/if}
		</Field.Field>

		<Field.Field orientation="horizontal">
			<Field.FieldContent>
				<Field.FieldLabel for="fest-engine-enabled">
					{m.settings_fest_engine_label()}
				</Field.FieldLabel>
				<Field.FieldDescription>{m.settings_fest_engine_hint()}</Field.FieldDescription>
			</Field.FieldContent>
			<Switch
				id="fest-engine-enabled"
				bind:checked={form.festEngineEnabled}
				{disabled}
				onCheckedChange={() => (form.submitError = '')}
			/>
		</Field.Field>
	</Field.FieldGroup>
</ToolSection>
