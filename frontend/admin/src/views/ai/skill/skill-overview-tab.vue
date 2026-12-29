<script setup lang="ts">
import type {
  AiSkillDependencyDiagnostics,
  AiSkillMetadata,
} from '@/api/ai/skill/model';

import { computed } from 'vue';

import { aiSkillInfo } from '@/api/ai/skill';
import { useI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

import { displayTime, formatBytes, isEmptyMetadata } from './helpers';

type SkillInfo = Awaited<ReturnType<typeof aiSkillInfo>>;

const props = defineProps<{
  info: SkillInfo;
  overviewDependency: AiSkillDependencyDiagnostics | null;
  overviewMetadata: AiSkillMetadata | null;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const hasOverviewMetadata = computed(
  () => !isEmptyMetadata(props.overviewMetadata),
);

/** 元数据数组展示：空数组显示 '-' */
function formatMetadataValues(values?: null | string[]): string {
  return values?.length ? values.join('、') : '-';
}

/** 依赖缺失提示文案；空数组表示该类别无缺失，全部为空则不返回任何条目 */
function dependencyIssues(
  dependency?: AiSkillDependencyDiagnostics | null,
): string[] {
  if (!dependency) {
    return [];
  }
  const issues: string[] = [];
  if (dependency.missingTools.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyMissingTools', {
        tools: dependency.missingTools.join('、'),
      }),
    );
  }
  if (dependency.missingPermissions.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyMissingPermissions', {
        permissions: dependency.missingPermissions.join('、'),
      }),
    );
  }
  if (dependency.unavailableMcpServers.length > 0) {
    issues.push(
      t('pages.ai.skill.dependencyUnavailableMcp', {
        servers: dependency.unavailableMcpServers.join('、'),
      }),
    );
  }
  return issues;
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="text-muted-foreground">{{ info.description }}</div>

    <div
      v-if="hasOverviewMetadata && overviewMetadata"
      class="flex flex-col gap-2 rounded border p-3"
    >
      <span class="font-medium">
        {{ $t('pages.ai.skill.metaTitle') }}
      </span>
      <dl class="grid grid-cols-1 gap-x-4 gap-y-2 text-xs md:grid-cols-2">
        <div v-if="overviewMetadata.version">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaVersion') }}
          </dt>
          <dd class="font-mono">{{ overviewMetadata.version }}</dd>
        </div>
        <div v-if="overviewMetadata.priority !== 0">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaPriority') }}
          </dt>
          <dd>{{ overviewMetadata.priority }}</dd>
        </div>
        <div v-if="overviewMetadata.tags.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaTags') }}
          </dt>
          <dd class="flex flex-wrap gap-1">
            <Tag v-for="tag in overviewMetadata.tags" :key="tag" color="cyan">
              {{ tag }}
            </Tag>
          </dd>
        </div>
        <div v-if="overviewMetadata.intents.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaIntents') }}
          </dt>
          <dd class="flex flex-wrap gap-1">
            <Tag
              v-for="intent in overviewMetadata.intents"
              :key="intent"
              color="geekblue"
            >
              {{ intent }}
            </Tag>
          </dd>
        </div>
        <div v-if="overviewMetadata.boundTools.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaBoundTools') }}
          </dt>
          <dd class="font-mono">
            {{ formatMetadataValues(overviewMetadata.boundTools) }}
          </dd>
        </div>
        <div v-if="overviewMetadata.requiredPermissions.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaRequiredPermissions') }}
          </dt>
          <dd class="font-mono">
            {{ formatMetadataValues(overviewMetadata.requiredPermissions) }}
          </dd>
        </div>
        <div v-if="overviewMetadata.mcpServerIds.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaMcpServerIds') }}
          </dt>
          <dd class="font-mono">
            {{ formatMetadataValues(overviewMetadata.mcpServerIds) }}
          </dd>
          <dd class="text-muted-foreground text-xs">
            {{ $t('pages.ai.skill.metaMcpHint') }}
          </dd>
        </div>
        <div v-if="overviewMetadata.variables.length">
          <dt class="text-muted-foreground">
            {{ $t('pages.ai.skill.metaVariables') }}
          </dt>
          <dd class="font-mono">
            {{ formatMetadataValues(overviewMetadata.variables) }}
          </dd>
        </div>
      </dl>
      <div
        v-if="dependencyIssues(overviewDependency).length > 0"
        class="flex flex-col gap-1 rounded border border-amber-300 bg-amber-500/10 p-2 text-xs text-amber-700"
      >
        <span class="font-medium">
          {{ $t('pages.ai.skill.dependencyMissingTitle') }}
        </span>
        <span
          v-for="(issue, index) in dependencyIssues(overviewDependency)"
          :key="index"
        >
          · {{ issue }}
        </span>
      </div>
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{ $t('pages.ai.skill.metaEmpty') }}
    </div>

    <dl class="grid grid-cols-2 gap-x-6 gap-y-3 text-xs md:grid-cols-3">
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewVersion') }}
        </dt>
        <dd>v{{ info.latestVersionNo }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewVersionCount') }}
        </dt>
        <dd>{{ info.versionCount }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewReferences') }}
        </dt>
        <dd>{{ info.activeReferenceCount }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewResources') }}
        </dt>
        <dd>{{ info.resourceCount }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewSize') }}
        </dt>
        <dd>{{ formatBytes(info.sizeBytes) }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewCreateTime') }}
        </dt>
        <dd>{{ displayTime(null, info.createTime) }}</dd>
      </div>
      <div>
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewUpdateTime') }}
        </dt>
        <dd>{{ displayTime(info.updateTime, info.createTime) }}</dd>
      </div>
      <div class="col-span-2 md:col-span-3">
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewSha256') }}
        </dt>
        <dd class="font-mono break-all">{{ info.sha256 }}</dd>
      </div>
      <div v-if="info.remark" class="col-span-2 md:col-span-3">
        <dt class="text-muted-foreground">
          {{ $t('pages.ai.skill.overviewRemark') }}
        </dt>
        <dd>{{ info.remark }}</dd>
      </div>
    </dl>
  </div>
</template>
