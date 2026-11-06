<script setup lang="ts">
import { useToast } from "../composables/toast";
const { items } = useToast();
</script>
<template>
  <div class="toasts" aria-live="polite">
    <div
      v-for="x in items"
      :key="x.id"
      class="toast"
      :class="{ error: x.error }"
    >
      {{ x.text }}
    </div>
  </div>
</template>
