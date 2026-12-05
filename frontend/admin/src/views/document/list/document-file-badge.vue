<script setup lang="ts">
import type { Component } from 'vue';

import { computed } from 'vue';

import { documentFileTypeMeta } from '@/views/document/shared';
import {
  FileExcelOutlined,
  FileImageOutlined,
  FileOutlined,
  FilePdfOutlined,
  FilePptOutlined,
  FileTextOutlined,
  FileWordOutlined,
  FileZipOutlined,
} from '@antdv-next/icons';

defineOptions({ name: 'DocumentFileBadge' });

const props = defineProps<{
  fileSuffix?: string;
}>();

/** 后缀到图标的映射：办公文档用专属图标，其余按大类归并。 */
const suffixIcons: Record<string, Component> = {
  csv: FileExcelOutlined,
  doc: FileWordOutlined,
  docx: FileWordOutlined,
  gif: FileImageOutlined,
  jpeg: FileImageOutlined,
  jpg: FileImageOutlined,
  md: FileTextOutlined,
  pdf: FilePdfOutlined,
  png: FileImageOutlined,
  ppt: FilePptOutlined,
  pptx: FilePptOutlined,
  rar: FileZipOutlined,
  svg: FileImageOutlined,
  txt: FileTextOutlined,
  webp: FileImageOutlined,
  xls: FileExcelOutlined,
  xlsx: FileExcelOutlined,
  zip: FileZipOutlined,
};

const tileClasses: Record<string, string> = {
  blue: 'bg-blue-500',
  cyan: 'bg-cyan-500',
  default: 'bg-slate-400',
  green: 'bg-emerald-500',
  orange: 'bg-orange-500',
  purple: 'bg-violet-500',
  red: 'bg-red-500',
};

const meta = computed(() => documentFileTypeMeta(props.fileSuffix));
const icon = computed(
  () => suffixIcons[meta.value.label.toLowerCase()] ?? FileOutlined,
);
const tileClass = computed(
  () => tileClasses[meta.value.color] ?? tileClasses.default,
);
</script>

<template>
  <span
    class="flex size-10 shrink-0 items-center justify-center rounded-xl text-[20px] text-white shadow-sm"
    :class="tileClass"
    :aria-label="$t('pages.document.list.fileType', { type: meta.label })"
    :title="meta.label"
    role="img"
  >
    <component :is="icon" />
  </span>
</template>
