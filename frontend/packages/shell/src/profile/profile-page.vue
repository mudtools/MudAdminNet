<script setup lang="ts">
import type { ProfileBinding, ProfileProvider, ProfileSummary } from './types';

import { onMounted, ref } from 'vue';

import { Page } from '@mud/ui/business/page';
import { message } from 'antdv-next';

import ProfileBindingsCard from './profile-bindings-card.vue';
import ProfileSummaryCard from './profile-summary-card.vue';

interface Props {
  provider: ProfileProvider;
  title?: string;
  /** 页头图标类名（如 `icon-[lucide--user-round]`） */
  icon?: string;
  /** 页头副标题说明 */
  description?: string;
}

const props = withDefaults(defineProps<Props>(), {
  title: '个人中心',
});

const summary = ref<ProfileSummary>();
const bindings = ref<ProfileBinding[]>([]);
const summaryLoading = ref(false);
const bindingsLoading = ref(false);
const summaryError = ref('');
const bindingsError = ref('');
const unbindingIds = ref<string[]>([]);

async function loadSummary() {
  summaryLoading.value = true;
  summaryError.value = '';
  try {
    summary.value = await props.provider.loadSummary();
  } catch (error) {
    console.error(error);
    summaryError.value = '个人资料加载失败，请稍后重试。';
  } finally {
    summaryLoading.value = false;
  }
}

async function loadBindings() {
  if (unbindingIds.value.length > 0) {
    return;
  }
  bindingsLoading.value = true;
  bindingsError.value = '';
  try {
    bindings.value = await props.provider.loadBindings();
  } catch (error) {
    console.error(error);
    bindingsError.value = '渠道绑定状态加载失败，请稍后重试。';
  } finally {
    bindingsLoading.value = false;
  }
}

async function handleUnbind(binding: ProfileBinding) {
  if (!props.provider.unbind) {
    return;
  }
  unbindingIds.value = [...unbindingIds.value, binding.id];
  try {
    await props.provider.unbind(binding.id);
    bindings.value = bindings.value.filter((item) => item.id !== binding.id);
    message.success('已取消渠道绑定。');
  } catch (error) {
    console.error(error);
    message.error('取消渠道绑定失败，请稍后重试。');
  } finally {
    unbindingIds.value = unbindingIds.value.filter((id) => id !== binding.id);
  }
}

onMounted(() => {
  void loadSummary();
  void loadBindings();
});
</script>

<template>
  <Page :description="description" :icon="icon" :title="title">
    <div class="flex flex-col gap-6">
      <ProfileSummaryCard
        :avatar="summary?.avatar"
        :items="summary?.items ?? []"
        :loading="summaryLoading"
        :name="summary?.name"
        :subtitle="summary?.subtitle"
        :tags="summary?.tags ?? []"
      />
      <div v-if="summaryError" class="text-sm text-[var(--ant-color-error)]">
        {{ summaryError }}
      </div>
      <ProfileBindingsCard
        :bindings="bindings"
        :error="bindingsError"
        :loading="bindingsLoading"
        :unbinding-ids="unbindingIds"
        @refresh="loadBindings"
        @unbind="handleUnbind"
      />
      <slot name="extra"></slot>
    </div>
  </Page>
</template>
