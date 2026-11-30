<script setup lang="ts">
import type { StartableDefinition } from '@mud/workflow/core';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  Button,
  Empty,
  Loading,
  PullRefresh,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';
import { resolveRegisteredAppRoute } from '@/utils/route';
import { groupStartables } from '@mud/workflow/core';

const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const router = useRouter();
const items = ref<StartableDefinition[]>([]);
// 移动端只做分组，不做常用/搜索，保持首屏轻量
const sections = computed(() => groupStartables(items.value));
const loading = ref(false);
const refreshing = ref(false);
const loaded = ref(false);
const loadError = ref('');
let requestSequence = 0;

async function load() {
  if (loading.value) return;
  if (!network.online) {
    loadError.value = '网络已断开，请恢复连接后重试。';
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
    loadError.value = errorMessage(reason);
  } finally {
    if (sequence === requestSequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

async function openBusinessForm(item: StartableDefinition) {
  const path = resolveRegisteredAppRoute(router, item.formPath);
  if (!path) {
    showToast('该业务表单暂未适配移动端，请在电脑端发起');
    return;
  }
  try {
    await router.push({
      path,
      query: {
        definitionId: String(item.definitionId),
        flowCode: item.flowCode,
        from: 'start-center',
      },
    });
  } catch {
    showToast('业务表单打开失败，请稍后重试');
  }
}

const removeResume = events.on('app:resume', () => void load());
const removeNetwork = events.on('network:change', (online) => {
  if (online) void load();
});
onMounted(() => void load());
onBeforeUnmount(() => {
  requestSequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <div class="start-list-page">
    <PageHeader title="发起流程" />
    <PullRefresh v-model="refreshing" @refresh="load()">
      <Loading v-if="loading && items.length === 0" class="page-loading" />
      <div v-else class="start-list">
        <section v-for="section in sections" :key="section.key">
          <h2 class="start-group-title">{{ section.title }}</h2>
          <article
            v-for="item in section.items"
            :key="String(item.definitionId)"
            class="start-card"
          >
            <div class="start-card-heading">
              <h3>{{ item.flowName }}</h3>
              <Tag type="primary">
                {{ item.formType === 0 ? '在线表单' : '业务表单' }}
              </Tag>
            </div>
            <p class="start-description">
              {{ item.description || item.formName || item.flowCode }}
            </p>
            <Button
              v-if="
                item.formType !== 0 &&
                resolveRegisteredAppRoute(router, item.formPath)
              "
              size="small"
              type="primary"
              @click="openBusinessForm(item)"
            >
              填写业务表单
            </Button>
            <p v-else-if="item.formType === 0" class="desktop-hint">
              请在电脑端发起
            </p>
            <p v-else class="desktop-hint">请前往电脑端</p>
          </article>
        </section>
        <Empty
          v-if="loaded && !loading && !loadError && items.length === 0"
          description="暂无可发起的流程"
        />
        <ErrorState
          v-if="loadError"
          :message="loadError"
          :offline="!network.online"
          @retry="load()"
        />
      </div>
    </PullRefresh>
  </div>
</template>

<style scoped>
.start-list-page {
  min-height: 100vh;
}

.page-loading {
  padding: 48px 0;
  text-align: center;
}

.start-list {
  padding: 10px 12px 24px;
}

.start-group-title {
  margin: 12px 2px 8px;
  font-size: 13px;
  font-weight: 600;
  color: var(--van-text-color-2);
}

.start-card {
  padding: 16px;
  margin-bottom: 10px;
  background: #fff;
  border-radius: 10px;
}

.start-card-heading {
  display: flex;
  gap: 10px;
  align-items: flex-start;
  justify-content: space-between;
}

.start-card h3 {
  flex: 1;
  margin: 0;
  font-size: 16px;
  line-height: 1.45;
}

.start-description {
  margin: 8px 0 12px;
  font-size: 12px;
  color: var(--van-text-color-3);
}

.desktop-hint {
  margin: 0;
  font-size: 13px;
  color: var(--van-text-color-2);
}
</style>
