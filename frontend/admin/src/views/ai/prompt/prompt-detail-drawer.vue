<script setup lang="ts">
import type {
  AiPrompt,
  AiPromptReference,
  AiPromptSlot,
  AiPromptVersion,
} from '@/api/ai/prompt/model';
import type { ID } from '@/api/common';

import { computed, ref, shallowRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiPromptInfo,
  aiPromptRollback,
  aiPromptVersions,
} from '@/api/ai/prompt';
import { useVbenDrawer } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Button, Empty, Space, Spin, TabPane, Tabs, Tag } from 'antdv-next';

import { findSlot, loadPromptSlots, variableToken } from './prompt-slots';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const router = useRouter();
const { copy } = useClipboard({ legacy: true });

const prompt = shallowRef<AiPrompt>();
const slots = shallowRef<AiPromptSlot[]>([]);
const versions = shallowRef<AiPromptVersion[]>([]);
const loading = ref(false);
const versionsLoading = ref(false);
const activeTab = ref('content');
const selectedVersion = ref<number>();

const slot = computed(() => findSlot(slots.value, prompt.value?.promptKey));

/** 与后端同一判据的变量集合：只做可见提示，硬校验在保存接口 */
const unknownVariables = computed(() => {
  const allowed = slot.value?.variables;
  if (!allowed) {
    return [];
  }
  const found = [
    ...(prompt.value?.content ?? '').matchAll(/\{\{\s*([a-zA-Z0-9_]+)\s*\}\}/g),
  ].map((match) => match[1] ?? '');
  return [...new Set(found)].filter((name) => !allowed.includes(name));
});

const references = computed(() => prompt.value?.references ?? []);

/** 当前展开的历史版本正文（列表只回填最新一版，旧版按需拉取） */
const previewContent = computed(
  () =>
    versions.value.find((item) => item.version === selectedVersion.value)
      ?.content ?? '',
);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onClosed() {
    prompt.value = undefined;
    versions.value = [];
    selectedVersion.value = undefined;
    activeTab.value = 'content';
  },
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { id } = drawerApi.getData() as { id: ID };
    loading.value = true;
    drawerApi.drawerLoading(true);
    try {
      slots.value = await loadPromptSlots();
      prompt.value = (await aiPromptInfo(id)) as AiPrompt;
      // 版本历史只随打开加载一次；切换版本用已回填的正文，不重复请求
      versionsLoading.value = true;
      versions.value = (await aiPromptVersions(id)) as AiPromptVersion[];
      versionsLoading.value = false;
    } catch {
      window.message.error(t('pages.ai.prompt.versionsLoadFailed'));
    } finally {
      versionsLoading.value = false;
      loading.value = false;
      drawerApi.drawerLoading(false);
    }
  },
});

function scopeLabel(scope: AiPromptReference['scope']) {
  if (scope === 'Draft') {
    return t('pages.ai.prompt.referenceScopeDraft');
  }
  return scope === 'Published'
    ? t('pages.ai.prompt.referenceScopePublished')
    : t('pages.ai.prompt.referenceScopeArchived');
}

function scopeColor(scope: AiPromptReference['scope']) {
  if (scope === 'Draft') {
    return 'orange';
  }
  return scope === 'Published' ? 'green' : 'default';
}

function openAgent(item: AiPromptReference) {
  drawerApi.close();
  void router.push({
    path: '/ai/agent',
    query: { agentId: String(item.agentId), agentName: item.agentName },
  });
}

async function copyContent() {
  await copy(prompt.value?.content ?? '');
  window.message.success(t('pages.ai.prompt.copySuccess'));
}

/** 展开某版正文：列表只回填最新一版，旧版按需拉取（避免一次传 N 段 100k 正文）。 */
async function previewVersion(item: AiPromptVersion) {
  if (selectedVersion.value === item.version) {
    selectedVersion.value = undefined;
    return;
  }
  selectedVersion.value = item.version;
  if (item.content !== null && item.content !== undefined) {
    return;
  }
  const id = prompt.value?.id;
  if (!id) {
    return;
  }
  const rows = (await aiPromptVersions(id, item.version)) as AiPromptVersion[];
  const loaded = rows.find((row) => row.version === item.version);
  if (loaded) {
    versions.value = versions.value.map((row) =>
      row.version === item.version ? loaded : row,
    );
  }
}

/** 回滚：把历史正文作为一次新编辑提交（版本号继续递增，不物理回退） */
function rollback(version: AiPromptVersion) {
  const current = prompt.value;
  if (!current) {
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.prompt.rollbackAction'),
    content: t('pages.ai.prompt.rollbackConfirm', { version: version.version }),
    okText: t('pages.common.confirm'),
    cancelText: t('pages.common.cancel'),
    onOk: async () => {
      await aiPromptRollback(current.id, {
        expectedVersion: current.version ?? 1,
        version: version.version,
      });
      window.message.success(t('pages.ai.prompt.rollbackSuccess'));
      // 回滚后号段继续增长，重新拉取详情与历史
      const { id } = drawerApi.getData() as { id: ID };
      prompt.value = (await aiPromptInfo(id)) as AiPrompt;
      versions.value = (await aiPromptVersions(id)) as AiPromptVersion[];
      emit('reload');
    },
  });
}
</script>

<template>
  <BasicDrawer
    :footer="false"
    :size="720"
    :title="$t('pages.ai.prompt.detailTitle')"
  >
    <Spin :spinning="loading">
      <div v-if="prompt" class="flex flex-col gap-4">
        <div class="flex flex-wrap items-center gap-2">
          <Tag color="blue">v{{ prompt.version ?? 1 }}</Tag>
          <Tag v-if="prompt.isSlot" color="processing">
            {{ $t('pages.ai.prompt.slotTag') }}
          </Tag>
          <span class="text-muted-foreground font-mono text-xs">
            {{ prompt.promptKey }}
          </span>
          <span class="text-muted-foreground text-xs">
            {{
              $t('pages.ai.prompt.charCount', { count: prompt.content.length })
            }}
          </span>
        </div>

        <Tabs v-model:active-key="activeTab">
          <TabPane key="content" :tab="$t('pages.ai.prompt.tabContent')">
            <div class="flex flex-col gap-2">
              <div v-if="slot" class="flex flex-wrap items-center gap-1.5">
                <span class="text-muted-foreground text-xs">
                  {{ $t('pages.ai.prompt.slotVariables') }}
                </span>
                <Tag
                  v-for="name in slot.variables"
                  :key="name"
                  class="font-mono"
                  color="blue"
                >
                  {{ variableToken(name) }}
                </Tag>
                <span
                  v-if="slot.variables.length === 0"
                  class="text-muted-foreground text-xs"
                >
                  {{ $t('pages.ai.prompt.slotVariablesEmpty') }}
                </span>
              </div>
              <div
                v-if="unknownVariables.length > 0"
                class="text-xs text-red-600"
                role="alert"
              >
                {{
                  $t('pages.ai.prompt.slotUnknownVariable', {
                    names: unknownVariables.join('、'),
                  })
                }}
              </div>
              <div class="flex justify-end">
                <Button size="small" @click="copyContent">
                  {{ $t('pages.ai.prompt.copyContent') }}
                </Button>
              </div>
              <pre
                v-text="prompt.content"
                class="bg-muted max-h-[60vh] overflow-auto rounded-md p-3 font-mono text-xs leading-5 break-words whitespace-pre-wrap"
              />
            </div>
          </TabPane>

          <TabPane key="versions" :tab="$t('pages.ai.prompt.tabVersions')">
            <Spin :spinning="versionsLoading">
              <Empty
                v-if="versions.length === 0"
                :description="$t('pages.ai.prompt.versionEmpty')"
              />
              <div v-else class="flex flex-col gap-2">
                <div
                  v-for="item in versions"
                  :key="item.version"
                  class="flex items-center gap-2 rounded-md border p-2"
                  :class="{
                    'border-primary/50': selectedVersion === item.version,
                  }"
                >
                  <Tag color="blue">v{{ item.version }}</Tag>
                  <span class="min-w-0 flex-1 truncate text-sm">
                    {{ item.name }}
                  </span>
                  <span class="text-muted-foreground text-xs">
                    {{
                      $t('pages.ai.prompt.charCount', {
                        count: item.contentLength,
                      })
                    }}
                  </span>
                  <span class="text-muted-foreground text-xs">
                    {{ formatDateTime(item.createTime ?? undefined) || '-' }}
                  </span>
                  <Space>
                    <Button
                      size="small"
                      type="link"
                      @click="previewVersion(item)"
                    >
                      {{ $t('pages.ai.prompt.tabContent') }}
                    </Button>
                    <Button
                      v-access:code="['ai:prompt:edit']"
                      danger
                      size="small"
                      type="link"
                      @click="rollback(item)"
                    >
                      {{ $t('pages.ai.prompt.rollbackAction') }}
                    </Button>
                  </Space>
                </div>
                <pre
                  v-if="previewContent"
                  v-text="previewContent"
                  class="bg-muted max-h-[40vh] overflow-auto rounded-md p-3 font-mono text-xs leading-5 break-words whitespace-pre-wrap"
                />
              </div>
            </Spin>
          </TabPane>

          <TabPane key="references" :tab="$t('pages.ai.prompt.tabReferences')">
            <Empty
              v-if="references.length === 0"
              :description="$t('pages.ai.prompt.referenceEmpty')"
            />
            <div v-else class="flex flex-col gap-2">
              <div
                v-for="item in references"
                :key="`${item.agentId}-${item.scope}`"
                class="flex items-center gap-2 rounded-md border p-2"
              >
                <Tag :color="scopeColor(item.scope)">
                  {{ scopeLabel(item.scope) }}
                </Tag>
                <span class="min-w-0 flex-1 truncate text-sm">
                  {{ item.agentName }}
                </span>
                <span class="text-muted-foreground font-mono text-xs">
                  {{ item.agentKey }}
                </span>
                <Tag v-if="item.pinnedVersion" color="default">
                  {{
                    $t('pages.ai.prompt.referencePinned', {
                      version: item.pinnedVersion,
                    })
                  }}
                </Tag>
                <Button size="small" type="link" @click="openAgent(item)">
                  {{ $t('pages.ai.prompt.referenceGoAgent') }}
                </Button>
              </div>
            </div>
          </TabPane>
        </Tabs>
      </div>
    </Spin>
  </BasicDrawer>
</template>
