<script setup lang="ts">
import type { MimicDesignerProps } from './composables/use-mimic-designer';

import { provide, reactive, ref } from 'vue';

import { Alert, Button, Drawer, Modal, Spin } from 'antdv-next';

import ApplicantCard from './components/ApplicantCard.vue';
import DesignerHeader from './components/DesignerHeader.vue';
import DesignerOverlays from './components/DesignerOverlays.vue';
import DesignerPreviewDrawer from './components/DesignerPreviewDrawer.vue';
import EndCard from './components/EndCard.vue';
import FlowColumn from './components/FlowColumn.vue';
import FlowOutline from './components/FlowOutline.vue';
import FlowReferenceRail from './components/FlowReferenceRail.vue';
import FormDesignTab from './components/FormDesignTab.vue';
import ReleasePanel from './components/ReleasePanel.vue';
import SimulateDrawer from './components/SimulateDrawer.vue';
import StepList from './components/StepList.vue';
import VersionDiffDrawer from './components/VersionDiffDrawer.vue';
import { FLOW_EDITOR_KEY } from './composables/use-flow-editor';
import { useMimicDesigner } from './composables/use-mimic-designer';
import FlowAdvancedPanel from './panels/FlowAdvancedPanel.vue';
import FlowPropertiesPanel from './panels/FlowPropertiesPanel.vue';

defineOptions({ name: 'MimicDesigner' });

const props = defineProps<MimicDesignerProps>();
const emit = defineEmits<{
  close: [];
  openVersion: [id: string];
  saved: [payload: { id: null | string }];
}>();

const designer = useMimicDesigner(props, emit);

provide(FLOW_EDITOR_KEY, designer.editorContext);

const d = reactive(designer);
/** WP4：对照侧栏当前选中字段，用于高亮与定位。 */
const selectedFieldPath = ref<null | string>(null);
</script>

<template>
  <div class="bg-background flex h-full min-h-0 flex-col">
    <DesignerHeader
      v-model:active-tab="d.activeTab"
      v-model:name="d.titleName"
      :can-copy="d.canCopy"
      :can-edit="d.document.canEdit"
      :can-publish="d.canPublish"
      :can-redo="d.canRedo"
      :can-undo="d.canUndo"
      :current-id="d.currentId"
      :dirty="d.dirty"
      :disabled="d.disabled"
      :definition-status="d.document.definitionStatus"
      :flow-code="d.document.flowCode"
      :is-publish="d.document.isPublish"
      :issues="d.issues"
      :last-saved-at="d.lastSavedAt"
      :mobile="d.isMobile"
      :outline-collapsed="d.outlineCollapsed"
      :revision="d.document.designRevision"
      :saving="d.saving"
      :show-outline="d.isDesktop && d.activeTab === 'flow'"
      @back="d.close"
      @download-json="d.downloadJson"
      @open-panel="d.panelOpen = true"
      @open-problems="d.problemOpen = true"
      @preview="d.openPreview"
      @publish="d.handlePublish"
      @redo="d.redo"
      @save="d.handleSave"
      @simulate="d.handleSimulate"
      @toggle-outline="d.outlineCollapsed = !d.outlineCollapsed"
      @undo="d.undo"
      @version-compare="d.handleVersionCompare"
      @version-copy="d.handleVersionCopy"
      @version-select="d.handleVersionSelect"
    />

    <Alert
      v-if="d.loadError"
      class="m-3"
      type="error"
      show-icon
      :message="d.loadError"
    />
    <Alert
      v-if="d.errorBannerText"
      class="mx-3 mt-3"
      type="error"
      show-icon
      :message="d.errorBannerText"
    />
    <Alert
      v-if="!d.errorBannerText && d.blockingWarning"
      class="mx-3 mt-3"
      type="warning"
      show-icon
      :description="d.blockingWarning.message"
    >
      <div class="flex flex-wrap gap-2">
        <Button size="small" type="primary" @click="d.openDescriptorGuide">
          {{ $t('pages.workflow.mimic.designer.gotoDescriptor') }}
        </Button>
        <Button size="small" @click="d.switchToOnlineForm">
          {{ $t('pages.workflow.mimic.designer.switchOnline') }}
        </Button>
        <Button size="small" @click="d.confirmSwitchToNoForm">
          {{ $t('pages.workflow.mimic.designer.switchNone') }}
        </Button>
      </div>
    </Alert>
    <Alert
      v-if="d.saveError"
      class="mx-3 mt-3"
      type="error"
      show-icon
      closable
      :message="d.saveError"
      @close="d.saveError = ''"
    />
    <Alert
      v-if="d.restoredDraftAt"
      class="mx-3 mt-3"
      type="info"
      show-icon
      :message="
        $t('pages.workflow.mimic.designer.restoredDraftNotice', {
          time: d.formatTime(d.restoredDraftAt),
        })
      "
    >
      <div class="mt-1">
        <Button size="small" @click="d.clearRestoredDraft">
          {{ $t('pages.workflow.mimic.designer.clearDraft') }}
        </Button>
      </div>
    </Alert>

    <div class="relative min-h-0 flex-1 overflow-hidden">
      <Spin :spinning="d.loading" class="designer-body-spin h-full w-full">
        <div class="flex h-full min-h-0 flex-col">
          <Alert
            v-if="d.disabled && !d.loadFailed"
            class="mx-3 mt-2"
            type="info"
            show-icon
            :message="$t('pages.workflow.mimic.designer.readonly')"
          />

          <div
            v-if="d.activeTab === 'flow'"
            class="flex min-h-0 flex-1 overflow-hidden"
          >
            <FlowOutline
              v-if="d.isDesktop && !d.outlineCollapsed"
              :document="d.document"
              :issues="d.issues"
              :selection="d.selection"
              @select="d.handleOutlineSelect"
            />
            <FlowColumn class="min-w-0" :wide="d.isDesktop && d.hasRootBranch">
              <ApplicantCard />
              <StepList parent-id="root" :steps="d.document.steps" />
              <EndCard />
            </FlowColumn>
            <FlowReferenceRail
              :descriptors="d.fieldDescriptors"
              :is-desktop="d.isDesktop"
              :selected="selectedFieldPath"
              :usage="d.fieldUsage"
              @select="selectedFieldPath = $event"
            />
            <aside
              v-if="d.isDesktop"
              class="bg-card border-border flex min-h-0 w-[360px] shrink-0 flex-col overflow-hidden border-l p-3"
            >
              <component
                :ref="d.bindDesktopPanel"
                :is="d.panelComponent"
                v-bind="d.panelProps"
                class="min-h-0 flex-1 overflow-y-auto"
                @done="d.handlePanelDone"
              />
            </aside>
          </div>

          <div
            v-else-if="d.activeTab === 'basic'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <div class="mx-auto w-full max-w-[720px] px-4 py-6">
              <FlowPropertiesPanel
                :category-list="d.categoryList"
                :form-path-list="d.formPathList"
              />
              <div class="border-border mt-6 border-t pt-6">
                <FlowAdvancedPanel />
              </div>
            </div>
          </div>

          <div
            v-if="d.activeTab === 'form'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <FormDesignTab
              :ref="d.bindFormDesignTab"
              :disabled="d.disabled || d.saving"
              @baseline="d.formSchemaBaseline = $event"
            />
          </div>

          <div
            v-show="d.activeTab === 'release'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <ReleasePanel
              :ref="d.bindReleasePanel"
              :can-publish="d.canPublish"
              :can-publish-form="d.canPublishForm"
              :dirty="d.dirty"
              :disabled="d.disabled || d.loading"
              :issues="d.issues"
              :payload="d.designerPayload"
              :payload-error="d.payloadError"
              @published="d.handlePublished"
              @save="d.handleSave"
            />
          </div>
        </div>
      </Spin>
    </div>

    <Drawer
      :open="d.panelOpen"
      :placement="d.isMobile ? 'bottom' : 'right'"
      :height="d.isMobile ? '88%' : undefined"
      :width="d.isMobile ? undefined : 400"
      :title="$t('pages.workflow.mimic.designer.propertyPanel')"
      @close="d.panelOpen = false"
    >
      <div class="flex h-full min-h-0 flex-col">
        <component
          :ref="d.bindMobilePanel"
          :is="d.panelComponent"
          v-bind="d.panelProps"
          class="min-h-0 flex-1 overflow-y-auto"
          @done="d.handlePanelDone"
        />
      </div>
    </Drawer>

    <DesignerOverlays
      :candidates="d.mappingCandidates"
      :describe="d.describeReference"
      :issues="d.issues"
      :problem-open="d.problemOpen"
      :refs="d.staleFieldRefs"
      :stale-count="d.staleFieldRefs.length"
      v-model:stale-open="d.staleRefOpen"
      @close-problem="d.problemOpen = false"
      @fix-stale="d.staleRefOpen = true"
      @locate-issue="d.handleLocate"
      @locate-ref="(reference) => d.locateStaleReference(reference)"
      @map-ref="(reference, target) => d.mapFieldReference(reference, target)"
      @remove-ref="(reference) => d.removeFieldReference(reference)"
      @remove-all-refs="d.removeAllFieldReferences(d.staleFieldRefs)"
      @revalidate="d.problemsRevalidate"
    />

    <Modal
      v-model:open="d.descriptorGuideOpen"
      :title="$t('pages.workflow.mimic.designer.descriptorGuide.title')"
      :width="420"
      :footer="null"
    >
      <p class="text-muted-foreground text-sm">
        {{ $t('pages.workflow.mimic.designer.descriptorGuide.content') }}
      </p>
      <div class="mt-4 flex flex-wrap justify-end gap-2">
        <Button @click="d.descriptorGuideOpen = false">
          {{ $t('pages.common.cancel') }}
        </Button>
        <Button @click="d.confirmSwitchToNoForm">
          {{ $t('pages.workflow.mimic.designer.switchNone') }}
        </Button>
        <Button @click="d.switchToOnlineForm">
          {{ $t('pages.workflow.mimic.designer.switchOnline') }}
        </Button>
        <Button type="primary" @click="d.openDescriptorGuide">
          {{ $t('pages.workflow.mimic.designer.gotoDescriptor') }}
        </Button>
      </div>
    </Modal>

    <SimulateDrawer
      v-model:open="d.simulateOpen"
      :definition-id="d.currentId"
      :document="d.document"
    />

    <VersionDiffDrawer
      v-model:open="d.versionCompareOpen"
      :base="d.diffBase"
      :target="d.diffTarget"
      :target-label="d.diffLabel"
    />

    <DesignerPreviewDrawer
      v-model:open="d.previewOpen"
      :detail-step="d.previewDetailStep"
      :document="d.previewSource"
      :name-map="d.nameMap"
      :selected-id="d.previewStepId"
      :status-text="d.previewStatusText"
      @select="(step) => (d.previewStepId = step.id)"
    />

    <component :is="d.HandlerPicker" @finish="d.handlePickerFinish" />
  </div>
</template>

<style scoped>
/*
 * Spin 的内容容器默认没有高度，会把内部的 h-full 链断成 auto，
 * 导致三列随内容一起撑高、由页面整体滚动。这里让容器填满 Spin 根节点，
 * 保证左大纲 / 中画布 / 右属性面板各自获得确定高度并独立滚动。
 */
:deep(.designer-body-spin > .ant-spin-container) {
  height: 100%;
  min-height: 0;
}
</style>
