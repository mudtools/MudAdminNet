<script setup lang="ts">
import type { ID } from '@/api/common';
import type { SysSensitiveTermRule } from '@/api/system/sensitive-term/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { menuList } from '@/api/system/menu';
import { roleOptionSelect } from '@/api/system/role';
import {
  sensitiveTermAdd,
  sensitiveTermInfo,
  sensitiveTermUpdate,
} from '@/api/system/sensitive-term';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL, parseDate, toIsoString } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { DatePicker, Form, FormItem, Switch } from 'antdv-next';
import { Dayjs } from 'dayjs';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value
    ? t('pages.system.sensitiveTerm.editTitle')
    : t('pages.system.sensitiveTerm.addTitle'),
);

type FormData = {
  alias: string;
  effectiveFrom?: Dayjs;
  effectiveTo?: Dayjs;
  enabled: boolean;
  exemptPerms: string;
  exemptRoleKeys: string;
  remark: string;
  ruleId?: ID;
  term: string;
  version?: number;
};

function getDefaultValues(): FormData {
  return {
    term: '',
    alias: '',
    enabled: true,
    effectiveFrom: undefined,
    effectiveTo: undefined,
    exemptRoleKeys: '',
    exemptPerms: '',
    remark: '',
    version: undefined,
    ruleId: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

type ListOption = { label: string; value: string };

const roleOptions = ref<ListOption[]>([]);
const permOptions = ref<ListOption[]>([]);
const exemptOptionsLoading = ref(false);
let exemptOptionsLoaded = false;

/** 逗号分隔的标识串与多选值互转（后端按逗号拆分并 trim） */
function splitKeys(value?: string) {
  return (value ?? '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
}

function dedupeOptions(items: ListOption[]) {
  const seen = new Set<string>();
  return items.filter((item) => {
    if (!item.value || seen.has(item.value)) {
      return false;
    }
    seen.add(item.value);
    return true;
  });
}

const exemptRoleKeys = computed({
  get: () => splitKeys(formData.value.exemptRoleKeys),
  set: (keys: string[]) => {
    formData.value.exemptRoleKeys = keys.join(',');
  },
});

const exemptPerms = computed({
  get: () => splitKeys(formData.value.exemptPerms),
  set: (perms: string[]) => {
    formData.value.exemptPerms = perms.join(',');
  },
});

/**
 * 豁免角色按 roleKey、豁免权限按菜单权限标识匹配（后端即按此判定）：
 * 角色取角色下拉选项，权限取菜单列表里的 perms。
 * 两个接口都受权限控制，取不到时选择器保留自由输入能力，不让字段变成不可用。
 */
async function loadExemptOptions() {
  if (exemptOptionsLoaded) {
    return;
  }
  exemptOptionsLoading.value = true;
  const [roles, menus] = await Promise.allSettled([
    roleOptionSelect(),
    menuList(),
  ]);
  if (roles.status === 'fulfilled') {
    roleOptions.value = dedupeOptions(
      (roles.value ?? []).map((role) => ({
        label: role.roleName || role.roleKey,
        value: role.roleKey,
      })),
    );
  }
  if (menus.status === 'fulfilled') {
    permOptions.value = dedupeOptions(
      (menus.value ?? [])
        .map((menu) => (menu.perms ?? '').trim())
        .filter(Boolean)
        .map((perms) => ({ label: perms, value: perms })),
    );
  }
  // 任一接口失败则下次打开重试一次
  exemptOptionsLoaded =
    roles.status === 'fulfilled' && menus.status === 'fulfilled';
  exemptOptionsLoading.value = false;
}

const formRules = ref<AntdFormRules<FormData>>({
  term: [
    { required: true, message: t('pages.system.sensitiveTerm.termRequired') },
    {
      max: 100,
      message: t('pages.system.sensitiveTerm.termMax'),
    },
  ],
  alias: [
    { required: true, message: t('pages.system.sensitiveTerm.aliasRequired') },
    {
      max: 100,
      message: t('pages.system.sensitiveTerm.aliasMax'),
    },
    {
      pattern: /^\S+$/,
      message: t('pages.system.sensitiveTerm.aliasNoWhitespace'),
    },
    {
      validator: async (_rule, value?: string) => {
        if (!value) {
          return;
        }
        // 与后端一致：别名必须含至少一个非字母/非数字字符，避免与正文字符混淆
        if (/^[\p{L}\p{N}]+$/u.test(value)) {
          throw new Error(t('pages.system.sensitiveTerm.aliasSymbol'));
        }
      },
    },
  ],
  effectiveTo: [
    {
      validator: async (_rule, value?: Dayjs) => {
        const from = formData.value.effectiveFrom;
        if (value && from && !value.isAfter(from)) {
          throw new Error(t('pages.system.sensitiveTerm.effectiveToAfterFrom'));
        }
      },
    },
  ],
  // 后端按 500 字符存这两个标识串，多选后仍需守住长度上限
  exemptPerms: [
    {
      validator: async (_rule, value?: string) => {
        if ((value ?? '').length > 500) {
          throw new Error(t('pages.system.sensitiveTerm.exemptPermsMax'));
        }
      },
    },
  ],
  exemptRoleKeys: [
    {
      validator: async (_rule, value?: string) => {
        if ((value ?? '').length > 500) {
          throw new Error(t('pages.system.sensitiveTerm.exemptRoleKeysMax'));
        }
      },
    },
  ],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      const { id } = modalApi.getData() as { id?: ID };
      isUpdate.value = !!id;
      void loadExemptOptions();
      if (isUpdate.value && id !== undefined) {
        const record = (await sensitiveTermInfo(id)) as SysSensitiveTermRule;
        formData.value = {
          ...getDefaultValues(),
          ruleId: record.ruleId,
          term: record.term ?? '',
          alias: record.alias ?? '',
          enabled: record.enabled,
          effectiveFrom: parseDate(record.effectiveFrom ?? undefined),
          effectiveTo: parseDate(record.effectiveTo ?? undefined),
          exemptRoleKeys: record.exemptRoleKeys ?? '',
          exemptPerms: record.exemptPerms ?? '',
          remark: record.remark ?? '',
          version: record.version ?? undefined,
        };
      }
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    const payload = {
      ruleId: data.ruleId,
      term: data.term.trim(),
      alias: data.alias.trim(),
      enabled: data.enabled,
      // 时刻统一按 UTC ISO 提交（无时区歧义）
      effectiveFrom: toIsoString(data.effectiveFrom) ?? null,
      effectiveTo: toIsoString(data.effectiveTo) ?? null,
      exemptRoleKeys: data.exemptRoleKeys.trim() || null,
      exemptPerms: data.exemptPerms.trim() || null,
      remark: data.remark.trim() || null,
      version: data.version,
    };
    await (isUpdate.value
      ? sensitiveTermUpdate(payload)
      : sensitiveTermAdd(payload));
    resetInitialized();
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="640">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        :label="$t('pages.system.sensitiveTerm.term')"
        name="term"
        :rules="formRules.term"
      >
        <Input
          allow-clear
          :maxlength="100"
          class="w-full"
          :placeholder="$t('pages.system.sensitiveTerm.termPlaceholder')"
          v-model:value="formData.term"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.sensitiveTerm.alias')"
        name="alias"
        :tooltip="$t('pages.system.sensitiveTerm.aliasExtra')"
        :rules="formRules.alias"
      >
        <Input
          allow-clear
          :maxlength="100"
          class="w-full"
          :placeholder="$t('pages.system.sensitiveTerm.aliasPlaceholder')"
          v-model:value="formData.alias"
        />
      </FormItem>
      <FormItem :label="$t('pages.common.enable')" name="enabled">
        <Switch
          :checked-children="$t('pages.common.enable')"
          :un-checked-children="$t('pages.common.disable')"
          v-model:checked="formData.enabled"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.sensitiveTerm.effectiveFrom')"
        name="effectiveFrom"
        :tooltip="$t('pages.system.sensitiveTerm.effectiveFromExtra')"
      >
        <DatePicker
          allow-clear
          class="w-full"
          show-time
          v-model:value="formData.effectiveFrom"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.sensitiveTerm.effectiveTo')"
        name="effectiveTo"
        :tooltip="$t('pages.system.sensitiveTerm.effectiveToExtra')"
        :rules="formRules.effectiveTo"
      >
        <DatePicker
          allow-clear
          class="w-full"
          show-time
          v-model:value="formData.effectiveTo"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.sensitiveTerm.exemptRoleKeys')"
        name="exemptRoleKeys"
        :tooltip="$t('pages.system.sensitiveTerm.exemptRoleKeysExtra')"
        :rules="formRules.exemptRoleKeys"
      >
        <Select
          v-model:value="exemptRoleKeys"
          allow-clear
          class="w-full"
          mode="tags"
          :token-separators="[',']"
          :options="roleOptions"
          :loading="exemptOptionsLoading"
          option-filter-prop="label"
          :placeholder="
            $t('pages.system.sensitiveTerm.exemptRoleKeysPlaceholder')
          "
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.sensitiveTerm.exemptPerms')"
        name="exemptPerms"
        :tooltip="$t('pages.system.sensitiveTerm.exemptPermsExtra')"
        :rules="formRules.exemptPerms"
      >
        <Select
          v-model:value="exemptPerms"
          allow-clear
          class="w-full"
          mode="tags"
          :token-separators="[',']"
          :options="permOptions"
          :loading="exemptOptionsLoading"
          option-filter-prop="label"
          :placeholder="$t('pages.system.sensitiveTerm.exemptPermsPlaceholder')"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.sensitiveTerm.remark')" name="remark">
        <TextArea
          :rows="3"
          :maxlength="500"
          allow-clear
          class="w-full"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
