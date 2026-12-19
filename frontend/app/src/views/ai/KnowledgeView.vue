<script setup lang="ts">
import { Icon } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudSheet from '@/components/MudSheet.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';

import { useKnowledgeView } from './composables/use-knowledge-view';

const {
  online,
  loadError,
  items,
  sheetOpen,
  activeItem,
  detail,
  documents,
  detailLoading,
  detailError,
  downloadingId,
  highlightDocumentId,
  canBrowse,
  canRead,
  canAskLibrary,
  showSkeleton,
  canDownload,
  load,
  recheck,
  open,
  download,
  askAboutLibrary,
  statusText,
  statusClass,
} = useKnowledgeView();
</script>

<template>
  <MudPage back :title="t('pages.app.ai.knowledge.title')">
    <!-- 无权限：明确说明缺哪个权限码，不发必然 403 的请求 -->
    <MudEmptyState
      v-if="!canBrowse"
      :description="t('pages.app.ai.knowledge.noPermissionDescription')"
      icon="lock"
      :title="t('pages.app.ai.knowledge.noPermissionTitle')"
    >
      <template #action>
        <button class="knowledge-retry" type="button" @click="recheck">
          {{ t('pages.app.ai.knowledge.recheck') }}
        </button>
      </template>
    </MudEmptyState>

    <MudErrorState
      v-else-if="loadError"
      :message="loadError"
      :offline="!online"
      @retry="load"
    />
    <div v-else-if="showSkeleton" class="knowledge-state">
      <MudSkeleton :rows="4" avatar variant="list" />
    </div>
    <MudEmptyState
      v-else-if="items.length === 0"
      :description="t('pages.app.ai.knowledge.emptyDescription')"
      icon="cluster-o"
      :title="t('pages.app.ai.knowledge.emptyTitle')"
    />
    <div v-else class="knowledge-list">
      <MudListItem
        v-for="item in items"
        :key="item.id"
        icon="cluster-o"
        :subtitle="
          t('pages.app.ai.knowledge.readyCount', {
            ready: item.readyDocumentCount,
            total: item.documentCount,
          })
        "
        :title="item.name"
        @click="open(item)"
      />
    </div>

    <MudSheet
      v-model="sheetOpen"
      :title="
        detail?.name ||
        activeItem?.name ||
        t('pages.app.ai.knowledge.knowledgeFallbackTitle')
      "
    >
      <MudErrorState
        v-if="detailError"
        :message="detailError"
        :offline="!online"
        @retry="activeItem && open(activeItem)"
      />
      <div v-else-if="detailLoading" class="knowledge-state">
        <MudSkeleton :rows="4" variant="list" />
      </div>
      <template v-else>
        <p class="knowledge-desc">
          {{ detail?.description || t('pages.app.ai.knowledge.noDescription') }}
        </p>
        <button
          v-if="canAskLibrary"
          class="knowledge-ask"
          type="button"
          @click="askAboutLibrary"
        >
          <Icon name="chat-o" size="16" />
          {{ t('pages.app.ai.knowledge.askLibrary') }}
        </button>
        <p v-if="!canDownload" class="knowledge-permission">
          {{
            canRead
              ? t('pages.app.ai.knowledge.readAclDenied')
              : t('pages.app.ai.knowledge.readPermissionDenied')
          }}
        </p>
        <MudEmptyState
          v-if="documents.length === 0"
          :description="t('pages.app.ai.knowledge.docsEmptyDescription')"
          icon="description"
          :title="t('pages.app.ai.knowledge.docsEmptyTitle')"
        />
        <div v-else class="knowledge-docs">
          <MudCard
            v-for="document in documents"
            :key="document.id"
            class="knowledge-doc"
            :class="{
              'knowledge-doc--highlight':
                String(document.id) === highlightDocumentId,
            }"
            :padded="false"
          >
            <div class="knowledge-doc__row">
              <div class="knowledge-doc__main">
                <p class="knowledge-doc__name">{{ document.fileName }}</p>
                <p class="knowledge-doc__meta">
                  <span
                    class="knowledge-tag"
                    :class="statusClass(document.status)"
                  >
                    {{ statusText(document.status) }}
                  </span>
                  <span>{{
                    t('pages.app.ai.knowledge.chunkCount', {
                      count: document.chunkCount,
                    })
                  }}</span>
                </p>
              </div>
              <button
                v-if="canDownload && document.canDownloadOriginal === true"
                class="knowledge-download"
                :aria-label="
                  t('pages.app.ai.knowledge.downloadAria', {
                    name: document.fileName,
                  })
                "
                :disabled="downloadingId === document.id"
                type="button"
                @click="download(document)"
              >
                <Icon
                  :name="downloadingId === document.id ? 'loading' : 'down'"
                  size="18"
                />
                {{
                  downloadingId === document.id
                    ? t('pages.app.ai.knowledge.downloading')
                    : t('pages.app.ai.knowledge.download')
                }}
              </button>
            </div>
          </MudCard>
        </div>
      </template>
    </MudSheet>
  </MudPage>
</template>

<style scoped>
.knowledge-state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.knowledge-list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
}

.knowledge-retry {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-5);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.knowledge-desc {
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
}

.knowledge-ask {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-md);
}

.knowledge-permission {
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.knowledge-docs {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
}

.knowledge-doc__row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  padding: var(--mud-space-3) var(--mud-space-4);
}

.knowledge-doc--highlight {
  outline: 2px solid var(--mud-color-primary);
  outline-offset: -1px;
}

.knowledge-doc__main {
  flex: 1;
  min-width: 0;
}

.knowledge-doc__name {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.knowledge-doc__meta {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.knowledge-tag {
  padding: 2px var(--mud-space-2);
  border-radius: var(--mud-radius-full);
}

.knowledge-tag.is-success {
  color: var(--mud-color-success-text);
  background: var(--mud-color-success-soft);
}

.knowledge-tag.is-danger {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.knowledge-tag.is-warning {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.knowledge-download {
  display: inline-flex;
  flex-shrink: 0;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.knowledge-download:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}
</style>
