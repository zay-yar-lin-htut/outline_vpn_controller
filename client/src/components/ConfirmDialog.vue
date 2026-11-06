<script setup lang="ts">
defineProps<{ title: string; message: string }>();
const emit = defineEmits(["confirm", "cancel"]);
</script>
<template>
  <div class="overlay" @click.self="emit('cancel')">
    <section
      class="dialog"
      role="alertdialog"
      aria-modal="true"
      :aria-label="title"
    >
      <h2>{{ title }}</h2>
      <p>{{ message }}</p>
      <div class="actions">
        <button class="button" @click="emit('cancel')">Cancel</button
        ><button class="button danger" @click="emit('confirm')">Confirm</button>
      </div>
    </section>
  </div>
</template>
