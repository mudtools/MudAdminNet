<script lang="ts" setup>
import { computed, h } from 'vue';

import { FormInputNumber, FormSelect } from '@/components/global/form';
import { ApiOutlined, AppstoreOutlined, ToolOutlined } from '@antdv-next/icons';
import {
  Alert,
  Col,
  Collapse,
  CollapsePanel,
  FormItem,
  Row,
  Segmented,
} from 'antdv-next';

import AgentSkillPicker from '../../agent-skill-picker.vue';
import { useAgentDraftContext } from '../../composables/agent-draft-context';

defineOptions({ name: 'AgentSkillsTab' });

const { draft, form, options, t } = useAgentDraftContext();
const {
  contextRules,
  formRules,
  numericRules,
  orchestrationAdvancedOpen,
  skillSubTab,
} = draft;
const {
  clearInvalidReferences,
  filteredMcpCards,
  filteredSkillCards,
  filteredToolCards,
  invalidMcpIds,
  invalidReferenceCount,
  invalidSkillVersionIds,
  invalidSubAgentIds,
  maxContextExtra,
  mcpKeyword,
  mcpMax,
  schemaLimit,
  skillKeyword,
  skillKeys,
  skillMax,
  skillSubTabOptions,
  subAgentOptions,
  toolKeyword,
  toolMax,
  upgradeSkill,
} = options;

const skillSubTabIcons = {
  mcp: h(ApiOutlined),
  skills: h(AppstoreOutlined),
  tools: h(ToolOutlined),
};
const skillSegmentedOptions = computed(() =>
  skillSubTabOptions.value.map((option) => ({
    ...option,
    icon: skillSubTabIcons[option.value],
  })),
);
</script>

<template>
  <div>
    <div class="mb-3">
      <Segmented
        v-model:value="skillSubTab"
        block
        :options="skillSegmentedOptions"
      />
    </div>
    <div v-show="skillSubTab === 'tools'">
      <div class="text-muted-foreground mb-2 text-xs leading-5">
        {{ t('pages.ai.agent.toolNamesExtra') }}
      </div>
      <FormItem
        class="agent-skill-field !mb-0"
        name="toolNames"
        :rules="formRules.toolNames"
      >
        <AgentSkillPicker
          v-model="form.toolNames"
          v-model:keyword="toolKeyword"
          :cards="filteredToolCards"
          :max="toolMax"
        />
        <div
          v-if="form.chatMode === 'ask' && form.toolNames.length > 0"
          class="text-muted-foreground mt-1 text-xs"
        >
          {{ t('pages.ai.agent.askToolFilterTip') }}
        </div>
      </FormItem>
    </div>
    <div v-show="skillSubTab === 'skills'">
      <div class="text-muted-foreground mb-2 text-xs leading-5">
        {{ t('pages.ai.agent.skillsExtra') }}
      </div>
      <FormItem
        class="agent-skill-field !mb-0"
        name="skillVersionIds"
        :rules="formRules.skillVersionIds"
      >
        <AgentSkillPicker
          v-model="skillKeys"
          v-model:keyword="skillKeyword"
          :cards="filteredSkillCards"
          :max="skillMax"
          @upgrade="upgradeSkill"
        />
      </FormItem>
    </div>
    <div v-show="skillSubTab === 'mcp'">
      <div class="text-muted-foreground mb-2 text-xs leading-5">
        {{ t('pages.ai.agent.mcpServersExtra') }}
      </div>
      <FormItem
        class="agent-skill-field !mb-0"
        name="mcpServerIds"
        :rules="formRules.mcpServerIds"
      >
        <AgentSkillPicker
          v-model="form.mcpServerIds"
          v-model:keyword="mcpKeyword"
          :cards="filteredMcpCards"
          :max="mcpMax"
        />
      </FormItem>
    </div>
    <Alert
      v-if="invalidReferenceCount > 0"
      class="!mt-3 !mb-0"
      type="warning"
      show-icon
    >
      <template #description>
        <div class="flex flex-wrap items-center gap-2">
          <span>
            {{
              t('pages.ai.agent.invalidReferencesTip', {
                count: invalidReferenceCount,
                mcp: invalidMcpIds.length,
                skill: invalidSkillVersionIds.length,
                agent: invalidSubAgentIds.length,
              })
            }}
          </span>
          <a-button size="small" type="link" @click="clearInvalidReferences">
            {{ t('pages.ai.agent.clearInvalidReferences') }}
          </a-button>
        </div>
      </template>
    </Alert>
    <div class="mt-4 border-t pt-4">
      <div class="agent-section-title">
        {{ t('pages.ai.agent.groupOrchestration') }}
      </div>
      <Row :gutter="16">
        <Col :span="12">
          <FormItem
            :label="t('pages.ai.agent.mode')"
            name="mode"
            :tooltip="t('pages.ai.agent.modeExtra')"
          >
            <FormSelect
              v-model:value="form.mode"
              :options="[
                {
                  label: t('pages.ai.agent.modeSingle'),
                  value: 'single',
                },
                {
                  label: t('pages.ai.agent.modeHierarchical'),
                  value: 'hierarchical',
                },
              ]"
            />
          </FormItem>
        </Col>
        <Col v-if="form.mode === 'hierarchical'" :span="12">
          <FormItem
            :label="t('pages.ai.agent.maxReferenceDepth')"
            name="maxReferenceDepth"
            :rules="numericRules.maxReferenceDepth"
            :tooltip="t('pages.ai.agent.maxReferenceDepthExtra')"
          >
            <FormInputNumber
              v-model:value="form.maxReferenceDepth"
              style="width: 100%"
              :max="
                schemaLimit(
                  ['orchestration'],
                  'maxReferenceDepth',
                  'maximum',
                  8,
                )
              "
              :min="
                schemaLimit(
                  ['orchestration'],
                  'maxReferenceDepth',
                  'minimum',
                  1,
                )
              "
              :precision="0"
            />
          </FormItem>
        </Col>
      </Row>
      <FormItem
        :label="t('pages.ai.agent.subAgents')"
        name="subAgentIds"
        :rules="formRules.subAgentIds"
        :tooltip="t('pages.ai.agent.subAgentsExtra')"
      >
        <FormSelect
          v-model:value="form.subAgentIds"
          mode="multiple"
          :max-count="
            schemaLimit(['orchestration'], 'subAgentIds', 'maxItems', 20)
          "
          :options="subAgentOptions"
          allow-clear
          :placeholder="t('pages.ai.agent.subAgentsPlaceholder')"
          show-search
        />
      </FormItem>
      <Collapse
        v-model:active-key="orchestrationAdvancedOpen"
        ghost
        size="small"
      >
        <CollapsePanel
          key="budget"
          :header="t('pages.ai.agent.advancedOptions')"
        >
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="t('pages.ai.agent.maxMessages')"
                name="maxMessages"
                :rules="numericRules.maxMessages"
              >
                <FormInputNumber
                  v-model:value="form.maxMessages"
                  style="width: 100%"
                  :max="
                    schemaLimit(
                      ['orchestration'],
                      'maxMessages',
                      'maximum',
                      200,
                    )
                  "
                  :min="
                    schemaLimit(['orchestration'], 'maxMessages', 'minimum', 1)
                  "
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="t('pages.ai.agent.maxContextChars')"
                name="maxContextChars"
                :rules="contextRules"
                :tooltip="maxContextExtra"
              >
                <FormInputNumber
                  v-model:value="form.maxContextChars"
                  style="width: 100%"
                  :max="
                    schemaLimit(
                      ['orchestration'],
                      'maxContextChars',
                      'maximum',
                      1_000_000,
                    )
                  "
                  :min="
                    schemaLimit(
                      ['orchestration'],
                      'maxContextChars',
                      'minimum',
                      1000,
                    )
                  "
                />
              </FormItem>
            </Col>
          </Row>
        </CollapsePanel>
      </Collapse>
    </div>
  </div>
</template>
