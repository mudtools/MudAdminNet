<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  Cell,
  CellGroup,
  Icon,
  Loading,
  Tag,
  Toast,
} from '@/adapters/mobile-ui';
import { ErrorState } from '@/components/ErrorState';
import { PageHeader } from '@/components/PageHeader';
import { TaskActionPanel } from '@/components/TaskActionPanel';
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';
import {
  displayValue,
  formatBytes,
  formatDateTime,
  safeHttpUrl,
} from '@/utils/format';
import { errorMessage } from '@/utils/errors';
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

async function load() {
  if (loading.value || !taskId.value) return;
  if (!network.online) {
    loadError.value = '网络已断开，无法加载任务详情。';
    return;
  }
  const current = ++sequence;
  loading.value = true;
  loadError.value = '';
  try {
    const value = await projection.detail(taskId.value);
    if (current !== sequence) return;
    detail.value = value;
    if (kind.value === 'copy' && value.unread) {
      void api.markTaskRead(taskId.value).catch(() => undefined);
    }
  } catch (reason) {
    if (current !== sequence) return;
    loadError.value = errorMessage(reason);
  } finally {
    if (current === sequence) loading.value = false;
  }
}

function succeeded(result: MobileTaskActionResult) {
  Toast(result.message);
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
watch(taskId, () => void load(), { immediate: true });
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
        @stale="load"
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
  color: var(--van-text-color-2);
  display: flex;
  font-size: 13px;
  gap: 8px;
  justify-content: center;
  padding: 60px 0;
}
.detail-hero {
  background: #fff;
  padding: 20px 16px;
}
.title-row {
  align-items: flex-start;
  display: flex;
  gap: 12px;
  justify-content: space-between;
}
.title-row h1 {
  flex: 1;
  font-size: 20px;
  line-height: 1.45;
  margin: 0;
}
.detail-hero > p {
  color: var(--van-primary-color);
  font-size: 13px;
  margin: 10px 0;
}
.meta {
  color: var(--van-text-color-2);
  display: flex;
  flex-wrap: wrap;
  font-size: 12px;
  gap: 6px 16px;
}
.invalid {
  background: #fff1f0;
  border-radius: 6px;
  color: var(--van-danger-color) !important;
  padding: 9px;
}
.detail-section {
  margin-top: 12px;
}
.section-title {
  align-items: center;
  display: flex;
  justify-content: space-between;
  padding: 6px 16px;
}
.section-title h2 {
  font-size: 15px;
  margin: 0;
}
.section-title > span {
  color: var(--van-text-color-3);
  font-size: 12px;
}
.form-section-title {
  background: #f7f8fa;
  color: var(--van-text-color-2);
  font-size: 12px;
  padding: 8px 16px;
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
  align-items: center;
  border-bottom: 1px solid #f5f5f5;
  color: inherit;
  display: flex;
  gap: 10px;
  padding: 12px 16px;
  text-decoration: none;
}
.attachments a > span {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}
.attachments strong {
  font-size: 13px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.attachments small {
  color: var(--van-text-color-3);
  font-size: 11px;
}
.empty-text {
  color: var(--van-text-color-3);
  font-size: 12px;
  margin: 0;
  padding: 18px;
  text-align: center;
}
.timeline {
  background: #fff;
  list-style: none;
  margin: 0;
  padding: 16px;
}
.timeline li {
  display: flex;
  gap: 12px;
  padding-bottom: 20px;
  position: relative;
}
.timeline li:not(:last-child)::before {
  background: #e8e8e8;
  bottom: 0;
  content: '';
  left: 4px;
  position: absolute;
  top: 12px;
  width: 1px;
}
.dot {
  background: var(--van-primary-color);
  border-radius: 50%;
  flex: 0 0 9px;
  height: 9px;
  margin-top: 4px;
}
.timeline li > div {
  flex: 1;
}
.timeline strong {
  display: block;
  font-size: 13px;
}
.timeline time {
  color: var(--van-text-color-3);
  display: block;
  font-size: 11px;
  margin-top: 4px;
}
.timeline p {
  color: var(--van-text-color-2);
  font-size: 12px;
  line-height: 1.6;
  margin: 7px 0 0;
}
.refresh-error {
  color: var(--van-danger-color);
  font-size: 12px;
  padding: 0 16px;
}
.readonly-footer {
  color: var(--van-text-color-3);
  font-size: 12px;
  padding: 30px 16px 20px;
  text-align: center;
}
</style>
