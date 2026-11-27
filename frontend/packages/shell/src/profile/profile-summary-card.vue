<script setup lang="ts">
import type { ProfileSummaryItem, ProfileTag } from './types';

import { Avatar, Card, Descriptions, Tag } from 'antdv-next';

interface Props {
  avatar?: string;
  items?: ProfileSummaryItem[];
  loading?: boolean;
  name?: string;
  subtitle?: string;
  tags?: ProfileTag[];
}

defineOptions({ inheritAttrs: false });

withDefaults(defineProps<Props>(), {
  avatar: '',
  items: () => [],
  loading: false,
  name: '',
  subtitle: '',
  tags: () => [],
});
</script>

<template>
  <Card :loading="loading" v-bind="$attrs">
    <div class="flex h-full flex-col items-center justify-center gap-6">
      <div class="flex flex-col items-center gap-5">
        <slot name="avatar">
          <Avatar :size="88" :src="avatar">
            {{ name?.charAt(0) }}
          </Avatar>
        </slot>
        <div class="flex flex-col items-center gap-2">
          <span class="text-foreground text-xl font-bold">{{ name }}</span>
          <slot name="subtitle">
            <span v-if="subtitle" class="text-muted-foreground text-sm">
              {{ subtitle }}
            </span>
          </slot>
          <div
            v-if="tags.length > 0"
            class="flex flex-wrap justify-center gap-1"
          >
            <Tag v-for="tag in tags" :key="tag.label" :color="tag.color">
              {{ tag.label }}
            </Tag>
          </div>
        </div>
      </div>
      <div
        v-if="items.length > 0"
        class="border-border w-full border-t px-6 pt-4"
      >
        <Descriptions :column="1" :items="items" />
      </div>
    </div>
  </Card>
</template>
