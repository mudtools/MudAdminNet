<script setup lang="ts">
import type { StartableDefinition } from '@mud/workflow/core';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import { Button, showToast, Tag } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSectionTitle from '@/components/MudSectionTitle.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';
import {
  describeBusinessForm,
  isOnlineFormDefinition,
} from '@/views/start/start-form-logic';
import { groupStartables, matchStartable } from '@mud/workflow/core';

const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const router = useRouter();

const items = ref<StartableDefinition[]>([]);
const keyword = ref('');
const loading = ref(false);
const refreshing = ref(false);
const loaded = ref(false);
const loadError = ref('');
const businessHint = ref('');
let requestSequence = 0;

const trimmedKeyword = computed(() => keyword.value.trim());
const filtered = computed(() =>
  items.value.filter((item) => matchStartable(item, keyword.value)),
);
const sections = computed(() => groupStartables(filtered.value));

async function load() {
  if (loading.value) return;
  if (!network.online) {
    loadError.value = t('pages.app.common.networkOffline');
    loaded.value = true;
    refreshing.value = false;
    return;
  }
  const sequence = ++requestSequence;
  loading.value = true;
  loadError.value = '';
  try {
    const rows = await api.listStartable();
    if (sequence !== requestSequence) return;
    items.value = rows;
    loaded.value = true;
  } catch (reason) {
    if (sequence !== requestSequence) return;
    loadError.value = errorMessage(reason, network.online);
  } finally {
    if (sequence === requestSequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

function subtitleOf(item: StartableDefinition) {
  return (
    item.description?.trim() ||
    item.formName?.trim() ||
    item.flowCode?.trim() ||
    ''
  );
}

function open(item: StartableDefinition) {
  if (!isOnlineFormDefinition(item)) {
    // 业务表单的 formPath 是 PC 端路由，端内没有对应页面：给可解释提示，不跳空白页。
    const hint = describeBusinessForm(item);
    businessHint.value = hint;
    showToast({ message: hint, position: 'bottom' });
    return;
  }
  businessHint.value = '';
  void router.push({
    name: 'start-form',
    params: { definitionId: String(item.definitionId) },
    query: item.flowName ? { flowName: item.flowName } : {},
  });
}

const removeResume = events.on('app:resume', () => void load());
const removeNetwork = events.on('network:change', (online) => {
  if (online && !loading.value) void load();
});

onMounted(() => void load());
onBeforeUnmount(() => {
  requestSequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back :title="t('pages.app.start.list.title')">
    <div class="start-toolbar">
      <MudSearchBar
        v-model="keyword"
        :placeholder="t('pages.app.start.list.searchPlaceholder')"
      />
    </div>

    <MudPullRefresh
      v-model:loading="refreshing"
      :disabled="!network.online"
      @refresh="load()"
    >
      <div class="start-body">
        <div v-if="loading && items.length === 0" class="start-state">
          <MudSkeleton :rows="4" variant="card" />
        </div>

        <div v-else-if="loadError && items.length === 0" class="start-state">
          <MudErrorState
            :message="loadError"
            :offline="!network.online"
            @retry="load()"
          />
        </div>

        <template v-else>
          <section v-for="section in sections" :key="section.key">
            <MudSectionTitle
              :subtitle="
                t('pages.app.start.list.sectionSubtitle', {
                  count: section.items.length,
                })
              "
              :title="section.title"
            />
            <div class="start-cards">
              <MudCard
                v-for="item in section.items"
                :key="String(item.definitionId)"
                class="start-card"
                :subtitle="subtitleOf(item)"
                :title="
                  item.flowName ||
                  item.flowCode ||
                  t('pages.app.start.list.unnamedFlow')
                "
              >
                <template #extra>
                  <Tag
                    :type="isOnlineFormDefinition(item) ? 'primary' : 'warning'"
                  >
                    {{
                      isOnlineFormDefinition(item)
                        ? t('pages.app.start.list.tagOnline')
                        : t('pages.app.start.list.tagBusiness')
                    }}
                  </Tag>
                </template>
                <div class="start-card__footer">
                  <span class="start-card__usage">
                    {{
                      item.usageCount
                        ? t('pages.app.start.list.usageCount', {
                            count: item.usageCount,
                          })
                        : t('pages.app.start.list.noUsage')
                    }}
                  </span>
                  <Button
                    :plain="!isOnlineFormDefinition(item)"
                    size="small"
                    :type="isOnlineFormDefinition(item) ? 'primary' : 'default'"
                    @click="open(item)"
                  >
                    {{
                      isOnlineFormDefinition(item)
                        ? t('pages.app.start.list.fillForm')
                        : t('pages.app.start.list.desktopStart')
                    }}
                  </Button>
                </div>
              </MudCard>
            </div>
          </section>

          <div
            v-if="loaded && !loading && filtered.length === 0"
            class="start-state"
          >
            <MudEmptyState
              :description="
                trimmedKeyword
                  ? t('pages.app.start.list.emptySearchDescription')
                  : t('pages.app.start.list.emptyDefaultDescription')
              "
              icon="apps-o"
              :title="
                trimmedKeyword
                  ? t('pages.app.start.list.emptySearchTitle')
                  : t('pages.app.start.list.emptyDefaultTitle')
              "
            />
          </div>
        </template>

        <div v-if="businessHint" class="start-state">
          <p class="start-hint" role="status">
            {{ businessHint }}
          </p>
        </div>
      </div>
    </MudPullRefresh>
  </MudPage>
</template>

<style scoped>
.start-toolbar {
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter) var(--mud-space-2);
}

.start-body {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding-bottom: var(--mud-space-6);
}

.start-state {
  padding: 0 var(--mud-mobile-page-gutter);
}

.start-cards {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  padding: 0 var(--mud-mobile-page-gutter);
}

.start-card__footer {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: space-between;
}

.start-card__usage {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.start-hint {
  padding: var(--mud-space-3);
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}
</style>
