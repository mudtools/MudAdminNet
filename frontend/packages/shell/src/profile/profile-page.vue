<script setup lang="ts">
import type { ProfileBinding, ProfileProvider, ProfileSummary } from './types';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';

import { Page } from '@mud/ui/business/page';
import { useI18n } from '@mud/ui/locales';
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
  title: '',
});

const { t: $t } = useI18n();

const pageTitle = computed(() => props.title || $t('profile.title'));

const summary = ref<ProfileSummary>();
const bindings = ref<ProfileBinding[]>([]);
const summaryLoading = ref(false);
const bindingsLoading = ref(false);
const summaryError = ref('');
const bindingsError = ref('');
const unbindingIds = ref<string[]>([]);
let summarySequence = 0;
let bindingsSequence = 0;
let unmounted = false;

async function loadSummary() {
  const current = ++summarySequence;
  summaryLoading.value = true;
  summaryError.value = '';
  try {
    const loaded = await props.provider.loadSummary();
    if (unmounted || current !== summarySequence) {
      return;
    }
    summary.value = loaded;
  } catch (error) {
    if (unmounted || current !== summarySequence) {
      return;
    }
    console.error(error);
    summaryError.value = $t('profile.loadSummaryFailed');
  } finally {
    if (current === summarySequence) {
      summaryLoading.value = false;
    }
  }
}

async function loadBindings() {
  const current = ++bindingsSequence;
  bindingsLoading.value = true;
  bindingsError.value = '';
  try {
    const loaded = await props.provider.loadBindings();
    if (unmounted || current !== bindingsSequence) {
      return;
    }
    bindings.value = loaded;
  } catch (error) {
    if (unmounted || current !== bindingsSequence) {
      return;
    }
    console.error(error);
    bindingsError.value = $t('profile.loadBindingsFailed');
  } finally {
    if (current === bindingsSequence) {
      bindingsLoading.value = false;
    }
  }
}

async function handleUnbind(binding: ProfileBinding) {
  if (!props.provider.unbind || unbindingIds.value.includes(binding.id)) {
    return;
  }
  unbindingIds.value = [...unbindingIds.value, binding.id];
  try {
    await props.provider.unbind(binding.id);
    if (unmounted) {
      return;
    }
    bindings.value = bindings.value.filter((item) => item.id !== binding.id);
    message.success($t('profile.unbindSuccess'));
  } catch (error) {
    if (unmounted) {
      return;
    }
    console.error(error);
    message.error($t('profile.unbindFailed'));
  } finally {
    unbindingIds.value = unbindingIds.value.filter((id) => id !== binding.id);
  }
}

onMounted(() => {
  void loadSummary();
  void loadBindings();
});

onBeforeUnmount(() => {
  unmounted = true;
});
</script>

<template>
  <Page :description="description" :icon="icon" :title="pageTitle">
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
