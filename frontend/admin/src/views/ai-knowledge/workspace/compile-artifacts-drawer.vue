<script setup lang="ts">
import type { AiKnowledgeCompileArtifactsVo } from '@/api/ai/knowledge/model';
import type { TableColumnsType } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeCompileArtifacts } from '@/api/ai/knowledge';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, Drawer, Empty, Segmented, Spin, Table, Tag } from 'antdv-next';

defineOptions({ name: 'AiKnowledgeCompileArtifactsDrawer' });

const props = defineProps<{
  documentId: string;
  fileName: string;
  knowledgeId: string;
  open: boolean;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useMudI18n();

type Section = 'pages' | 'tree' | 'wiki';

const section = ref<Section>('tree');
const loading = ref(false);
const error = ref('');
const artifacts = ref<AiKnowledgeCompileArtifactsVo | null>(null);

const sectionOptions = computed(() => [
  { label: t('pages.ai.knowledge.compileArtifactsTreeTitle'), value: 'tree' },
  { label: t('pages.ai.knowledge.compileArtifactsPagesTitle'), value: 'pages' },
  { label: t('pages.ai.knowledge.compileArtifactsWikiTitle'), value: 'wiki' },
]);

const pageColumns = computed<TableColumnsType<Record<string, unknown>>>(() => [
  {
    title: t('pages.ai.knowledge.compileArtifactsPageNo'),
    dataIndex: 'pageNo',
    key: 'pageNo',
    width: 90,
  },
  {
    title: t('pages.ai.knowledge.compileArtifactsColTitle'),
    dataIndex: 'title',
    key: 'title',
  },
  {
    title: t('pages.ai.knowledge.compileArtifactsColSummary'),
    dataIndex: 'summary',
    key: 'summary',
    ellipsis: true,
  },
]);

const wikiColumns = computed<TableColumnsType<Record<string, unknown>>>(() => [
  {
    title: t('pages.ai.knowledge.compileArtifactsColScope'),
    dataIndex: 'scope',
    key: 'scope',
    width: 100,
  },
  {
    title: t('pages.ai.knowledge.compileArtifactsColTitle'),
    dataIndex: 'title',
    key: 'title',
  },
  {
    title: t('pages.ai.knowledge.compileArtifactsColSummary'),
    dataIndex: 'summary',
    key: 'summary',
    ellipsis: true,
  },
  {
    title: t('pages.ai.knowledge.compileArtifactsColKeywords'),
    dataIndex: 'keywords',
    key: 'keywords',
    width: 220,
  },
]);

function scopeLabel(scope: string) {
  return scope === 'document'
    ? t('pages.ai.knowledge.compileArtifactsScopeDocument')
    : t('pages.ai.knowledge.compileArtifactsScopeSection');
}

/** 请求令牌：关闭/切换文档时丢弃过期响应，避免旧文档产物覆盖当前抽屉 */
let loadToken = 0;

async function load() {
  if (!props.open) {
    return;
  }
  const token = ++loadToken;
  loading.value = true;
  error.value = '';
  artifacts.value = null;
  try {
    const result = await aiKnowledgeCompileArtifacts(
      props.knowledgeId,
      props.documentId,
    );
    if (token !== loadToken || !props.open) {
      return;
    }
    artifacts.value = result;
  } catch (caught) {
    if (token !== loadToken || !props.open) {
      return;
    }
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.compileArtifactsLoadFailed');
  } finally {
    if (token === loadToken) {
      loading.value = false;
    }
  }
}

watch(
  () => [props.open, props.documentId],
  ([open]) => {
    if (open) {
      void load();
      return;
    }
    loadToken += 1;
    loading.value = false;
  },
  { immediate: true },
);
</script>

<template>
  <Drawer
    :open="open"
    :size="860"
    :title="t('pages.ai.knowledge.compileArtifactsTitle', { name: fileName })"
    @close="emit('update:open', false)"
  >
    <Spin :spinning="loading">
      <div class="flex min-h-0 flex-col gap-3">
        <div class="flex flex-wrap items-center gap-2">
          <Segmented
            :value="section"
            :options="sectionOptions"
            size="small"
            @change="(value: unknown) => (section = value as Section)"
          />
          <Tag
            v-if="artifacts"
            :color="artifacts.truncated ? 'warning' : 'default'"
          >
            {{
              artifacts.truncated
                ? $t('pages.ai.knowledge.compileArtifactsTruncated')
                : $t('pages.ai.knowledge.compileArtifactsComplete')
            }}
          </Tag>
        </div>

        <Alert
          v-if="artifacts?.stale"
          :message="$t('pages.ai.knowledge.compileArtifactsStale')"
          show-icon
          type="warning"
        />

        <Alert v-if="error" :message="error" show-icon type="error" />

        <template v-else-if="artifacts">
          <!-- 结构树：按层级缩进的只读列表，节点类型用标签区分 -->
          <div
            v-if="section === 'tree'"
            class="flex flex-col gap-0.5 overflow-auto rounded-lg border p-2"
          >
            <div
              v-for="node in artifacts.structureNodes"
              :key="node.id"
              class="flex items-start gap-2 text-xs"
              :style="{ paddingLeft: `${node.level * 16}px` }"
            >
              <Tag class="shrink-0" color="blue" size="small">{{
                node.nodeType
              }}</Tag>
              <div class="min-w-0">
                <div class="font-medium">
                  {{ node.title }}
                  <span v-if="node.pageNo" class="text-muted-foreground">
                    · {{ $t('pages.ai.knowledge.compileArtifactsPageNo') }}
                    {{ node.pageNo }}
                  </span>
                </div>
                <div
                  v-if="node.summary"
                  class="text-muted-foreground line-clamp-2"
                >
                  {{ node.summary }}
                </div>
              </div>
            </div>
            <Empty
              v-if="artifacts.structureNodes.length === 0"
              :description="$t('pages.ai.knowledge.compileArtifactsEmpty')"
            />
          </div>

          <Table
            v-else-if="section === 'pages'"
            :columns="pageColumns"
            :data-source="artifacts.pages"
            :pagination="false"
            :row-key="(row: Record<string, unknown>) => String(row.pageNo)"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'title'">
                {{ record.title || '-' }}
              </template>
              <template v-else-if="column.key === 'summary'">
                {{ record.summary || '-' }}
              </template>
              <template v-else>{{ record[column.key!] }}</template>
            </template>
          </Table>

          <Table
            v-else
            :columns="wikiColumns"
            :data-source="artifacts.wiki"
            :pagination="false"
            row-key="refId"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'scope'">
                <Tag size="small">{{ scopeLabel(String(record.scope)) }}</Tag>
              </template>
              <template v-else-if="column.key === 'keywords'">
                <Tag
                  v-for="keyword in (record.keywords as string[]) ?? []"
                  :key="keyword"
                  size="small"
                >
                  {{ keyword }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'summary'">
                {{ record.summary || '-' }}
              </template>
              <template v-else>{{ record[column.key!] }}</template>
            </template>
          </Table>
        </template>

        <Empty
          v-else-if="!error"
          :description="$t('pages.ai.knowledge.compileArtifactsEmpty')"
        />
      </div>
    </Spin>
  </Drawer>
</template>
