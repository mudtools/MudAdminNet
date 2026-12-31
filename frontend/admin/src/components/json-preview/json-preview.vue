<script lang="ts" setup>
import VueJsonPretty from 'vue-json-pretty';
import 'vue-json-pretty/lib/styles.css';

type JsonPreviewData =
  boolean | null | number | Record<string, unknown> | string | unknown[];

defineProps<{ data: JsonPreviewData }>();
</script>

<template>
  <VueJsonPretty :data="data" :deep="3" :show-length="true" path="res" />
</template>

<style>
html[class='dark'] {
  .vjs-tree-node:hover {
    background-color: #333;
  }
}
</style>
