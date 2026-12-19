<script setup lang="ts">
import type { StartFormNode } from '@/services/start-form';

import { computed } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import { $t as t } from '@/locales';
import {
  createStartFormRow,
  evaluateLinkage,
  readPath,
} from '@/services/start-form';
import StartFormField from '@/views/start/components/StartFormField.vue';

/**
 * 在线表单节点渲染器（自递归）。
 *
 * - 展示型节点（提示/分隔线/标题）原样输出文本，不解析 HTML；
 * - 分组容器（subForm）按 `parent.child` 路径下钻一层作用域；
 * - 子表单（group）逐行渲染，行内联动按行独立求值；
 * - 字段权限 hidden 与联动隐藏的节点不渲染，提交前由 `stripHiddenFields` 剥离。
 */

const props = defineProps<{
  basePath: string;
  disabled: boolean;
  errors: Record<string, string>;
  nodes: StartFormNode[];
}>();

/** 表单数据由父组件持有，这里只做就地读写（行内增删与字段赋值都不替换对象） */
const scope = defineModel<Record<string, unknown>>('scope', { required: true });

const linkage = computed(() => evaluateLinkage(props.nodes, scope.value));

function isHidden(node: StartFormNode) {
  if (node.hidden) return true;
  return node.field ? linkage.value[node.field]?.hidden === true : false;
}

const visibleNodes = computed(() =>
  props.nodes.filter((node) => !isHidden(node)),
);

function pathOf(node: StartFormNode) {
  if (!node.field) return props.basePath;
  return props.basePath ? `${props.basePath}.${node.field}` : node.field;
}

function scopeOf(node: StartFormNode) {
  if (!node.field) return scope.value;
  const value = readPath(scope.value, node.field);
  return value && typeof value === 'object'
    ? (value as Record<string, unknown>)
    : {};
}

function rowsOf(node: StartFormNode): unknown[] {
  if (!node.field) return [];
  const value = readPath(scope.value, node.field);
  return Array.isArray(value) ? value : [];
}

function valueOf(node: StartFormNode) {
  return node.field ? readPath(scope.value, node.field) : undefined;
}

function setValue(node: StartFormNode, value: unknown) {
  if (!node.field) return;
  scope.value[node.field] = value;
}

function addRow(node: StartFormNode) {
  const rows = rowsOf(node);
  rows.push(createStartFormRow(node));
}

function removeRow(node: StartFormNode, index: number) {
  const rows = rowsOf(node);
  rows.splice(index, 1);
}
</script>

<template>
  <div class="start-form-nodes">
    <template v-for="node in visibleNodes" :key="node.key">
      <p
        v-if="node.kind === 'display'"
        class="start-form-nodes__display"
        :class="`is-${node.display?.variant ?? 'text'}`"
      >
        {{ node.display?.text }}
      </p>

      <MudCard
        v-else-if="node.kind === 'container'"
        class="start-form-nodes__group"
        :title="node.title"
      >
        <StartFormNodes
          :base-path="pathOf(node)"
          :disabled="disabled"
          :errors="errors"
          :nodes="node.children ?? []"
          :scope="scopeOf(node)"
        />
      </MudCard>

      <section v-else-if="node.kind === 'rows'" class="start-form-nodes__rows">
        <p class="start-form-nodes__rows-title">{{ node.title }}</p>
        <div
          v-for="(row, index) in rowsOf(node)"
          :key="`${node.key}-${index}`"
          class="start-form-nodes__row"
        >
          <header class="start-form-nodes__row-head">
            <span>
              {{ t('pages.app.start.form.rowLabel', { index: index + 1 }) }}
            </span>
            <button
              :aria-label="
                t('pages.app.start.form.removeRowAria', {
                  index: index + 1,
                  title: node.title,
                })
              "
              class="start-form-nodes__row-remove"
              :disabled="disabled"
              type="button"
              @click="removeRow(node, index)"
            >
              <Icon name="delete-o" size="16" />
            </button>
          </header>
          <StartFormNodes
            :base-path="`${pathOf(node)}.${index}`"
            :disabled="disabled"
            :errors="errors"
            :nodes="node.children ?? []"
            :scope="(row ?? {}) as Record<string, unknown>"
          />
        </div>
        <button
          class="start-form-nodes__add"
          :disabled="disabled"
          type="button"
          @click="addRow(node)"
        >
          <Icon name="plus" size="14" />
          {{ t('pages.app.start.form.addRow') }}
        </button>
      </section>

      <StartFormField
        v-else
        :disabled="disabled"
        :error="errors[pathOf(node)]"
        :model-value="valueOf(node)"
        :node="node"
        @update:model-value="setValue(node, $event)"
      />
    </template>
  </div>
</template>

<style scoped>
.start-form-nodes {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-4);
}

.start-form-nodes__display {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-tertiary);
}

.start-form-nodes__display.is-title {
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.start-form-nodes__display.is-divider {
  padding-top: var(--mud-space-3);
  border-top: 1px solid var(--mud-color-border);
}

.start-form-nodes__display.is-alert {
  padding: var(--mud-space-3);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.start-form-nodes__rows {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
}

.start-form-nodes__rows-title {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text-secondary);
}

.start-form-nodes__row {
  padding: var(--mud-space-3);
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.start-form-nodes__row-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.start-form-nodes__row-remove {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-danger);
  background: none;
  border: 0;
}

.start-form-nodes__add {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 1px dashed var(--mud-color-primary);
  border-radius: var(--mud-radius-md);
}
</style>
