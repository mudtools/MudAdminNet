<script lang="ts" setup>
import {
  FormInput,
  FormSelect,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { Col, FormItem, Row } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';

defineOptions({ name: 'AgentBasicTab' });

const { draft, form, t } = useAgentDraftContext();
const { domainOptions, formRules, isUpdate } = draft;
</script>

<template>
  <div>
    <div
      class="bg-muted/40 text-muted-foreground mb-4 rounded-md px-3 py-2 text-xs"
    >
      {{ t('pages.ai.agent.assetFieldsHint') }}
    </div>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.agentKey')"
          name="agentKey"
          :rules="formRules.agentKey"
          :tooltip="isUpdate ? t('pages.ai.agent.agentKeyExtra') : undefined"
        >
          <FormInput
            v-model:value="form.agentKey"
            allow-clear
            :disabled="isUpdate"
            :maxlength="100"
            :placeholder="t('pages.ai.agent.agentKeyPlaceholder')"
          />
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.name')"
          name="name"
          :rules="formRules.name"
        >
          <FormInput v-model:value="form.name" allow-clear :maxlength="100" />
        </FormItem>
      </Col>
    </Row>
    <Row :gutter="16">
      <Col :span="12">
        <FormItem
          :label="t('pages.ai.agent.icon')"
          name="icon"
          :tooltip="t('pages.ai.agent.iconExtra')"
        >
          <IconPicker
            v-model="form.icon"
            :placeholder="t('pages.ai.agent.iconPlaceholder')"
          />
        </FormItem>
      </Col>
      <Col :span="12">
        <FormItem
          :label="t('pages.common.status')"
          name="status"
          :tooltip="t('pages.ai.agent.statusExtra')"
        >
          <FormSelect
            v-model:value="form.status"
            :options="[
              { label: t('pages.ai.agent.enabled'), value: '0' },
              { label: t('pages.ai.agent.disabled'), value: '1' },
            ]"
          />
        </FormItem>
      </Col>
    </Row>
    <FormItem
      :label="t('pages.ai.agent.visibleDomains')"
      name="visibleDomains"
      :rules="formRules.visibleDomains"
      :tooltip="t('pages.ai.agent.visibleDomainsExtra')"
    >
      <FormSelect
        v-model:value="form.visibleDomains"
        mode="multiple"
        :options="domainOptions"
        :placeholder="t('pages.ai.agent.visibleDomainsPlaceholder')"
      />
    </FormItem>
    <FormItem :label="t('pages.ai.agent.description')" name="description">
      <TextArea
        v-model:value="form.description"
        :maxlength="500"
        :rows="3"
        allow-clear
      />
    </FormItem>
  </div>
</template>
