<script setup lang="ts">
import { useDocumentVisibility, useFileDialog } from '@vueuse/core';
import { onWatcherCleanup, shallowRef, useTemplateRef, watchEffect } from 'vue';

import { m } from '#lib/paraglide/messages.js';
import { type CameraStatus, scanFromCamera } from '#lib/utils/barcodeCamera.js';
import { type BarcodeFormat, readBarcodeFromImage } from '#lib/utils/barcodeReader.js';

const { formats } = defineProps<{ formats: readonly BarcodeFormat[] }>();
const emit = defineEmits<{ detect: [text: string] }>();
const video = useTemplateRef<HTMLVideoElement>('video');
const { open, onChange } = useFileDialog({ accept: 'image/*', multiple: false, reset: true });
const visible = useDocumentVisibility();
const camera = shallowRef<CameraStatus>('starting');
const reading = shallowRef(false);
const error = shallowRef('');
const messages = {
	starting: m.scanner_camera_starting(),
	scanning: '',
	unavailable: m.scanner_camera_unavailable(),
	denied: m.scanner_camera_denied(),
	failed: m.scanner_failed()
};
watchEffect(() => {
	if (!video.value || visible.value !== 'visible' || reading.value) return;
	camera.value = 'starting';
	onWatcherCleanup(
		scanFromCamera(
			video.value,
			() => formats,
			(text) => emit('detect', text),
			(status) => (camera.value = status)
		)
	);
});
onChange((files) => {
	void readImage(files);
});
async function readImage(files: FileList | null) {
	const image = files?.[0];
	if (!image) return;
	reading.value = true;
	error.value = '';
	try {
		const text = await readBarcodeFromImage(image, formats);
		if (text) emit('detect', text);
		else error.value = m.scanner_image_no_code();
	} catch {
		error.value = m.scanner_image_unreadable();
	} finally {
		reading.value = false;
	}
}
</script>

<template>
	<div class="form-stack">
		<video
			v-show="camera === 'scanning' && !reading"
			ref="video"
			muted
			playsinline
			aria-hidden="true"
			class="max-h-[45dvh] w-full rounded-xl bg-black"
		/>
		<p role="status" class="hint">{{ reading ? m.scanner_image_reading() : messages[camera] }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="button" class="secondary" :disabled="reading" @click="open()">
			{{ m.scanner_image_action() }}
		</button>
	</div>
</template>
