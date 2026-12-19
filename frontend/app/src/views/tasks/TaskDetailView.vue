<script setup lang="ts">
import type { MobileTaskActionResult, MobileTaskDetail } from '@/types/mobile';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Icon, showToast, Tag } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import TaskActionPanel from '@/components/TaskActionPanel.vue';
import { $t as t } from '@/locales';
import { dictLabel, useDictOptions } from '@/utils/dict';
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
import { DictEnum, resolveStorageUrl } from '@mud/foundation';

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
/** 任务范围文案集中在 wf_task_scope 字典，与列表页签同口径 */
const scopeOptions = useDictOptions(DictEnum.WF_TASK_SCOPE);
const kindLabel = computed(
  () => dictLabel(scopeOptions.value, kind.value) || kind.value,
);
let sequence = 0;

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL || '';

// 后端本地存储只返回站点相对路径，H5 与原生包都要补上 API 基址后才能打开。
function attachmentHref(url: string) {
  return safeHttpUrl(resolveStorageUrl(url, apiBaseUrl));
}

const attachments = computed(() =>
  (detail.value?.attachments ?? [])
    .map((file) => ({ ...file, href: attachmentHref(file.url) }))
    .filter((file) => file.href),
);

// 隐藏字段已由服务端 MobileTaskProjection 剔除；端上再按 label 过滤会把同名的可见字段一起隐藏。

async function load(reset = false) {
  if ((loading.value && !reset) || !taskId.value) return;
  if (reset) {
    sequence += 1;
    detail.value = null;
  }
  if (!network.online) {
    loadError.value = t('pages.app.tasks.detail.offline');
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
      // 抄送已读失败必须可见，否则用户会以为已读成功而反复进入详情。
      void api
        .markTaskRead(value.hisTaskId || requestedTaskId)
        .catch((reason) => showToast(errorMessage(reason)));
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

// 认领不离开详情：办理人变了但任务仍在待办，必须重载才能拿到同意/驳回等动作。
function claimed(result: MobileTaskActionResult) {
  showToast(result.message);
  void load(true);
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
  <MudPage back :title="t('pages.app.tasks.detail.title')">
    <MudSkeleton v-if="loading && !detail" :rows="5" variant="detail" />
    <MudErrorState
      v-else-if="loadError && !detail"
      :message="loadError"
      :offline="!network.online"
      @retry="load"
    />

    <div v-else-if="detail" class="task-detail">
      <section class="hero">
        <div class="hero__title">
          <h1>{{ detail.title }}</h1>
          <Tag plain type="primary">{{ kindLabel }}</Tag>
        </div>
        <p class="hero__flow">{{ detail.flowName }} · {{ detail.nodeName }}</p>
        <dl class="hero__meta">
          <div>
            <dt>{{ t('pages.app.tasks.detail.initiator') }}</dt>
            <dd>{{ detail.createByName || '-' }}</dd>
          </div>
          <div>
            <dt>{{ t('pages.app.tasks.detail.createTime') }}</dt>
            <dd>{{ formatDateTime(detail.createTime) }}</dd>
          </div>
        </dl>
        <p v-if="detail.invalidReason" class="hero__invalid" role="alert">
          {{ detail.invalidReason }}
        </p>
      </section>

      <MudCard
        class="task-detail__card"
        :subtitle="t('pages.app.tasks.detail.formReadonlySubtitle')"
        :title="t('pages.app.tasks.detail.formTitle')"
      >
        <template v-if="detail.formSections.length">
          <div
            v-for="(section, index) in detail.formSections"
            :key="index"
            class="form-section"
          >
            <p v-if="section.title" class="form-section__title">
              {{ section.title }}
            </p>
            <dl class="field-list">
              <div
                v-for="field in section.fields"
                :key="field.label"
                class="field-row"
              >
                <dt>{{ field.label }}</dt>
                <dd>{{ displayValue(field.value) }}</dd>
              </div>
            </dl>
          </div>
        </template>
        <p v-else class="empty-text">
          {{ t('pages.app.tasks.detail.noForm') }}
        </p>
      </MudCard>

      <MudCard
        class="task-detail__card"
        :subtitle="
          t('pages.app.tasks.detail.attachmentSubtitle', {
            count: attachments.length,
          })
        "
        :title="t('pages.app.tasks.detail.attachments')"
      >
        <div v-if="attachments.length" class="attachments">
          <a
            v-for="file in attachments"
            :key="file.id"
            class="attachment"
            :href="file.href"
            rel="noopener noreferrer"
            target="_blank"
          >
            <Icon name="description-o" size="20" />
            <span class="attachment__main">
              <strong>{{ file.name }}</strong>
              <small>{{ formatBytes(file.size) }}</small>
            </span>
            <Icon class="attachment__arrow" name="arrow" />
          </a>
        </div>
        <p v-else class="empty-text">
          {{ t('pages.app.tasks.detail.noAttachments') }}
        </p>
      </MudCard>

      <MudCard
        class="task-detail__card"
        :subtitle="
          t('pages.app.tasks.detail.timelineSubtitle', {
            count: detail.timeline.length,
          })
        "
        :title="t('pages.app.tasks.detail.timelineTitle')"
      >
        <ol v-if="detail.timeline.length" class="timeline">
          <li
            v-for="(item, index) in detail.timeline"
            :key="`${item.time}-${index}`"
          >
            <span class="timeline__dot" />
            <div class="timeline__body">
              <strong>{{ item.actor }} · {{ item.action }}</strong>
              <time>{{ formatDateTime(item.time) }}</time>
              <p v-if="item.comment">{{ item.comment }}</p>
            </div>
          </li>
        </ol>
        <p v-else class="empty-text">
          {{ t('pages.app.tasks.detail.noTimeline') }}
        </p>
      </MudCard>

      <p v-if="loadError" class="refresh-error" role="alert">
        {{ loadError }}
      </p>

      <TaskActionPanel
        v-if="canSubmit"
        :task="detail"
        @claimed="claimed"
        @stale="load(true)"
        @success="succeeded"
      />
      <p v-else class="readonly-footer">
        {{ t('pages.app.tasks.detail.readonlyFooter') }}
      </p>
    </div>
  </MudPage>
</template>

<style scoped>
.task-detail {
  padding-bottom: var(--mud-space-6);
}

.hero {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
  background: var(--mud-color-surface);
}

.hero__title {
  display: flex;
  gap: var(--mud-space-3);
  align-items: flex-start;
  justify-content: space-between;
}

.hero__title h1 {
  flex: 1;
  margin: 0;
  font-size: var(--mud-font-size-xl);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
}

.hero__flow {
  margin: var(--mud-space-2) 0 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
}

.hero__meta {
  display: grid;
  gap: var(--mud-space-1);
  margin: var(--mud-space-3) 0 0;
}

.hero__meta div {
  display: flex;
  gap: var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
}

.hero__meta dt {
  flex: 0 0 56px;
  color: var(--mud-color-text-tertiary);
}

.hero__meta dd {
  margin: 0;
  color: var(--mud-color-text-secondary);
}

.hero__invalid {
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
  border-radius: var(--mud-radius-medium);
}

.task-detail__card {
  margin: var(--mud-space-3) var(--mud-mobile-page-gutter) 0;
}

.form-section + .form-section {
  margin-top: var(--mud-space-4);
}

.form-section__title {
  margin: 0 0 var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text-tertiary);
}

.field-list {
  display: grid;
  gap: var(--mud-space-2);
  margin: 0;
}

.field-row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: baseline;
  justify-content: space-between;
  font-size: var(--mud-font-size-medium);
  line-height: var(--mud-line-height-base);
}

.field-row dt {
  flex: 0 0 96px;
  color: var(--mud-color-text-tertiary);
}

.field-row dd {
  flex: 1;
  margin: 0;
  color: var(--mud-color-text);
  text-align: right;
  overflow-wrap: break-word;
}

.attachments {
  display: grid;
  gap: var(--mud-space-2);
}

.attachment {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: var(--mud-space-2) var(--mud-space-3);
  color: inherit;
  text-decoration: none;
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.attachment__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.attachment strong {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  white-space: nowrap;
}

.attachment small {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.attachment__arrow {
  color: var(--mud-color-text-disabled);
}

.timeline {
  padding: 0;
  margin: 0;
  list-style: none;
}

.timeline li {
  position: relative;
  display: flex;
  gap: var(--mud-space-3);
  padding-bottom: var(--mud-space-4);
}

.timeline li:last-child {
  padding-bottom: 0;
}

.timeline li:not(:last-child)::before {
  position: absolute;
  top: 14px;
  bottom: 0;
  left: 4px;
  width: 1px;
  content: '';
  background: var(--mud-color-border);
}

.timeline__dot {
  flex: 0 0 9px;
  height: 9px;
  margin-top: 5px;
  background: var(--mud-color-primary);
  border-radius: var(--mud-radius-full);
}

.timeline__body {
  flex: 1;
  min-width: 0;
}

.timeline strong {
  display: block;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text);
}

.timeline time {
  display: block;
  margin-top: 2px;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.timeline p {
  margin: var(--mud-space-2) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-secondary);
}

.empty-text {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}

.refresh-error {
  padding: 0 var(--mud-mobile-page-gutter);
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-danger);
}

.readonly-footer {
  padding: var(--mud-space-6) var(--mud-mobile-page-gutter) 0;
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}
</style>
