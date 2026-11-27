<script setup lang="ts">
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  Cell,
  CellGroup,
  Icon,
  Loading,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import TaskActionPanel from '@/components/TaskActionPanel.vue';
import { errorMessage } from '@/utils/errors';
import {
  displayValue,
  formatBytes,
  formatDateTime,
  safeHttpUrl,
} from '@/utils/format';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useProjection,
  useSession,
} from '@/utils/inject';

const route = useRoute();
const router = useRouter();
const projection = useProjection();
const api = useMobileApi();
const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const detail = ref<MobileTaskDetail | null>(null);
const loading = ref(false);
const loadError = ref('');
const taskId = computed(() => String(route.params.taskId || ''));
const kind = computed(() => String(route.params.kind || 'wait'));
const canSubmit = computed(
  () => kind.value === 'wait' && session.authenticated,
);
let sequence = 0;

async function load(reset = false) {
  if ((loading.value && !reset) || !taskId.value) return;
  if (reset) {
    sequence += 1;
    detail.value = null;
  }
  if (!network.online) {
    loadError.value = '网络已断开，无法加载任务详情。';
    loading.value = false;
    return;
  }
  const current = ++sequence;
  const requestedTaskId = taskId.value;
  const requestedKind = kind.value;
  loading.value = true;
  loadError.value = '';
  try {
    const value = await projection.detail(requestedTaskId);
    if (
      current !== sequence ||
      requestedTaskId !== taskId.value ||
      requestedKind !== kind.value
    ) {
      return;
    }
    detail.value = value;
    if (requestedKind === 'copy' && value.unread) {
      void api.markTaskRead(requestedTaskId).catch(() => undefined);
    }
  } catch (reason) {
    if (current !== sequence) return;
    loadError.value = errorMessage(reason);
  } finally {
    if (current === sequence) loading.value = false;
  }
}

function succeeded(result: MobileTaskActionResult) {
  showToast(result.message);
  void router.replace({ name: 'tasks', params: { kind: 'wait' } });
}

function visibleFields(section: {
  fields: { label: string; value: unknown }[];
}) {
  return section.fields.filter(
    (field) => detail.value?.fieldPermissions[field.label] !== 'hidden',
  );
}

const removeResume = events.on('app:resume', () => void load());
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load();
});
watch(taskId, () => void load(true), { immediate: true });
onBeforeUnmount(() => {
  sequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <div class="task-detail-page">
    <PageHeader title="任务详情" back />
    <Loading v-if="loading && !detail" class="loading" type="spinner"
      >加载中</Loading
    >
    <ErrorState
      v-else-if="loadError && !detail"
      :message="loadError"
      :offline="!network.online"
      @retry="load"
    />

    <template v-else-if="detail">
      <header class="detail-hero">
        <div class="title-row">
          <h1>{{ detail.title }}</h1>
          <Tag plain type="primary">{{
            kind === 'wait' ? '待办' : kind === 'copy' ? '抄送' : '已办'
          }}</Tag>
        </div>
        <p>{{ detail.flowName }} · {{ detail.nodeName }}</p>
        <div class="meta">
          <span>发起人：{{ detail.createByName || '-' }}</span>
          <span>版本：{{ detail.version }}</span>
        </div>
        <p v-if="detail.invalidReason" class="invalid" role="alert">
          {{ detail.invalidReason }}
        </p>
      </header>

      <section class="detail-section">
        <div class="section-title">
          <h2>表单内容</h2>
          <Tag type="primary" plain>移动端只读</Tag>
        </div>
        <CellGroup inset>
          <template
            v-for="(section, index) in detail.formSections"
            :key="index"
          >
            <div v-if="section.title" class="form-section-title">
              {{ section.title }}
            </div>
            <Cell
              v-for="field in visibleFields(section)"
              :key="field.label"
              :title="field.label"
              :value="displayValue(field.value)"
              title-class="field-label"
              value-class="field-value"
            />
          </template>
        </CellGroup>
        <p v-if="!detail.formSections.length" class="empty-text">
          暂无表单内容
        </p>
      </section>

      <section class="detail-section">
        <div class="section-title">
          <h2>附件</h2>
          <span>{{ detail.attachments.length }}</span>
        </div>
        <div class="attachments">
          <a
            v-for="file in detail.attachments"
            :key="file.id"
            :href="safeHttpUrl(file.url)"
            rel="noopener noreferrer"
            target="_blank"
          >
            <Icon name="description-o" size="22" />
            <span
              ><strong>{{ file.name }}</strong
              ><small>{{ formatBytes(file.size) }}</small></span
            >
            <Icon name="arrow" />
          </a>
          <p v-if="!detail.attachments.length" class="empty-text">暂无附件</p>
        </div>
      </section>

      <section class="detail-section">
        <div class="section-title">
          <h2>办理记录</h2>
          <span>{{ detail.timeline.length }}</span>
        </div>
        <ol class="timeline">
          <li
            v-for="(item, index) in detail.timeline"
            :key="`${item.time}-${index}`"
          >
            <span class="dot" />
            <div>
              <strong>{{ item.actor }} · {{ item.action }}</strong
              ><time>{{ formatDateTime(item.time) }}</time>
              <p>{{ item.comment }}</p>
            </div>
          </li>
        </ol>
        <p v-if="!detail.timeline.length" class="empty-text">暂无办理记录</p>
      </section>

      <p v-if="loadError" class="refresh-error">{{ loadError }}</p>
      <TaskActionPanel
        v-if="canSubmit"
        :task="detail"
        @stale="load(true)"
        @success="succeeded"
      />
      <div v-else class="readonly-footer">
        抄送与已办任务仅供查看，不允许移动端办理。
      </div>
    </template>
  </div>
</template>

<style scoped>
.task-detail-page {
  min-height: 100vh;
  padding-bottom: 24px;
}

.loading {
  display: flex;
  gap: 8px;
  justify-content: center;
  padding: 60px 0;
  font-size: 13px;
  color: var(--van-text-color-2);
}

.detail-hero {
  padding: 20px 16px;
  background: #fff;
}

.title-row {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  justify-content: space-between;
}

.title-row h1 {
  flex: 1;
  margin: 0;
  font-size: 20px;
  line-height: 1.45;
}

.detail-hero > p {
  margin: 10px 0;
  font-size: 13px;
  color: var(--van-primary-color);
}

.meta {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 16px;
  font-size: 12px;
  color: var(--van-text-color-2);
}

.invalid {
  padding: 9px;
  color: var(--van-danger-color) !important;
  background: #fff1f0;
  border-radius: 6px;
}

.detail-section {
  margin-top: 12px;
}

.section-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 16px;
}

.section-title h2 {
  margin: 0;
  font-size: 15px;
}

.section-title > span {
  font-size: 12px;
  color: var(--van-text-color-3);
}

.form-section-title {
  padding: 8px 16px;
  font-size: 12px;
  color: var(--van-text-color-2);
  background: #f7f8fa;
}

.field-label {
  flex: 0 0 94px;
}

.field-value {
  color: var(--van-text-color);
  text-align: right;
}

.attachments {
  background: #fff;
}

.attachments a {
  display: flex;
  gap: 10px;
  align-items: center;
  padding: 12px 16px;
  color: inherit;
  text-decoration: none;
  border-bottom: 1px solid #f5f5f5;
}

.attachments a > span {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.attachments strong {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 13px;
  white-space: nowrap;
}

.attachments small {
  font-size: 11px;
  color: var(--van-text-color-3);
}

.empty-text {
  padding: 18px;
  margin: 0;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}

.timeline {
  padding: 16px;
  margin: 0;
  list-style: none;
  background: #fff;
}

.timeline li {
  position: relative;
  display: flex;
  gap: 12px;
  padding-bottom: 20px;
}

.timeline li:not(:last-child)::before {
  position: absolute;
  top: 12px;
  bottom: 0;
  left: 4px;
  width: 1px;
  content: '';
  background: #e8e8e8;
}

.dot {
  flex: 0 0 9px;
  height: 9px;
  margin-top: 4px;
  background: var(--van-primary-color);
  border-radius: 50%;
}

.timeline li > div {
  flex: 1;
}

.timeline strong {
  display: block;
  font-size: 13px;
}

.timeline time {
  display: block;
  margin-top: 4px;
  font-size: 11px;
  color: var(--van-text-color-3);
}

.timeline p {
  margin: 7px 0 0;
  font-size: 12px;
  line-height: 1.6;
  color: var(--van-text-color-2);
}

.refresh-error {
  padding: 0 16px;
  font-size: 12px;
  color: var(--van-danger-color);
}

.readonly-footer {
  padding: 30px 16px 20px;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}
</style>
