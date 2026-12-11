<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Menu } from '@/api/system/menu/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { menuAdd, menuInfo, menuList, menuUpdate } from '@/api/system/menu';
import { useVbenDrawer } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormTreeSelect as TreeSelect,
} from '@/components/global/form';
import { addFullName, cloneDeep, getPopupContainer, listToTree } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL, MENU_DOMAINS } from '@mud/foundation';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Checkbox, Form, FormItem, RadioGroup, Skeleton } from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

interface ModalProps {
  /** 新增时的默认域（跟随当前页签或父行），缺省管理端 */
  domain?: string;
  id?: ID;
  record?: FormData;
  update?: boolean;
}

/** 保存后回传该记录所属域，供列表按域落位 */
const emit = defineEmits<{ reload: [domain?: string] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? t('pages.common.edit') : t('pages.common.add');
});
const loading = ref(false);

type FormData = Partial<Menu> & {
  activeMenu?: string;
  ext?: string;
  queryParam?: string;
};

function getDefaultValues(domain?: null | string): FormData {
  return {
    activeMenu: '',
    businessAppId: undefined,
    component: '',
    domain: domain ?? MENU_DOMAINS.admin,
    ext: '',
    icon: '',
    isCache: 'Y',
    isFrame: 'N',
    i18nKey: '',
    menuId: undefined,
    mobile: false,
    menuName: '',
    menuType: 'M',
    orderNum: 1,
    parentId: 0,
    path: '',
    perms: '',
    queryParam: '',
    status: '0',
    visible: '0',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const menuTreeData = ref<any[]>([]);

const showNotButton = computed(() => formData.value.menuType !== 'F');
const showMenu = computed(() => formData.value.menuType === 'C');
const showMenuOrButton = computed(() => formData.value.menuType !== 'M');
const menuTypeOptions = computed(() => [
  { label: t('pages.system.menu.types.directory'), value: 'M' },
  { label: t('pages.system.menu.types.menu'), value: 'C' },
  { label: t('pages.system.menu.types.button'), value: 'F' },
]);
const domainOptions = computed(() => [
  { label: t('pages.system.menu.domainAdmin'), value: 'admin' },
  { label: t('pages.common.bizDomain'), value: 'biz' },
]);
const pathPlaceholder = computed(() => {
  return formData.value.isFrame === '0'
    ? t('pages.system.menu.pathPlaceholderExternal')
    : t('pages.system.menu.pathPlaceholderInternal');
});

const formTooltips = computed(() => ({
  activeMenu: t('pages.system.menu.tooltip.activeMenu'),
  businessAppId: t('pages.system.menu.tooltip.businessAppId'),
  component: t('pages.system.menu.tooltip.component'),
  domain: t('pages.system.menu.tooltip.domain'),
  mobile: t('pages.system.menu.tooltip.mobile'),
  ext: t('pages.system.menu.tooltip.ext'),
  icon: t('pages.system.menu.tooltip.icon'),
  isCache: t('pages.system.menu.tooltip.isCache'),
  isFrame: t('pages.system.menu.tooltip.isFrame'),
  i18nKey: t('pages.system.menu.tooltip.i18nKey'),
  menuName: t('pages.system.menu.tooltip.menuName'),
  orderNum: t('pages.system.menu.tooltip.orderNum'),
  path: t('pages.system.menu.tooltip.path'),
  perms: t('pages.system.menu.tooltip.perms'),
  queryParam: t('pages.system.menu.tooltip.queryParam'),
  status: t('pages.system.menu.tooltip.status'),
  visible: t('pages.system.menu.tooltip.visible'),
}));

const formRules = computed<AntdFormRules<FormData>>(() => ({
  component:
    formData.value.path && !/^https?:\/\//.test(formData.value.path)
      ? [
          {
            message: t('pages.system.menu.rules.componentRequired'),
            required: true,
          },
          {
            validator: async (_rule, value) => {
              if (value && (value.startsWith('/') || value.endsWith('/'))) {
                throw new Error(t('pages.system.menu.rules.componentSlash'));
              }
            },
          },
        ]
      : [],
  domain: [{ required: true, message: t('ui.formRules.selectRequired') }],
  menuName: [{ required: true, message: t('ui.formRules.required') }],
  orderNum: [{ required: true, message: t('ui.formRules.required') }],
  parentId: [{ required: true, message: t('ui.formRules.selectRequired') }],
  path:
    formData.value.isFrame === '0'
      ? [
          {
            message: t('pages.system.menu.rules.externalRequired'),
            required: true,
          },
          {
            message: t('pages.system.menu.rules.externalInvalid'),
            pattern: /^https?:\/\//,
          },
        ]
      : [
          {
            message: t('pages.system.menu.rules.pathRequired'),
            required: true,
          },
          {
            validator: async (_rule, value) => {
              if (value && value.startsWith('/')) {
                throw new Error(t('pages.system.menu.rules.pathSlash'));
              }
            },
          },
        ],
}));

async function setupMenuSelect() {
  // 上级菜单树按当前表单域拉取：跨域选父会被服务端拒绝（按钮继承父菜单域边界），
  // 因此在源头上就只提供同域节点。
  const menuArray = await menuList({ domain: formData.value.domain });
  // support i18n
  menuArray.forEach((item) => {
    item.menuName = t(item.i18nKey || item.menuName);
  });
  // const folderArray = menuArray.filter((item) => item.menuType === 'M');
  /**
   * 这里需要过滤掉按钮类型
   * 不允许在按钮下添加数据
   */
  const filteredList = menuArray.filter((item) => item.menuType !== 'F');
  const menuTree = listToTree(filteredList, { id: 'menuId', pid: 'parentId' });
  const fullMenuTree = [
    {
      menuId: 0,
      menuName: t('menu.root'),
      children: menuTree,
    },
  ];
  addFullName(fullMenuTree, 'menuName', ' / ');

  menuTreeData.value = fullMenuTree;
}

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);
    loading.value = true;

    const {
      domain: defaultDomain,
      id,
      record: importRecord,
      update,
    } = drawerApi.getData() as ModalProps;
    isUpdate.value = !!update;

    if (importRecord) {
      // 导入配置: 仅取表单已知字段(白名单)预填, 清空主键, 走新增流程
      const defaults = getDefaultValues(importRecord.domain ?? defaultDomain);
      const picked: FormData = {};
      for (const key of Object.keys(defaults) as (keyof FormData)[]) {
        if (importRecord[key] !== undefined) {
          (picked[key] as unknown) = importRecord[key];
        }
      }
      formData.value = {
        ...defaults,
        ...picked,
        menuId: undefined,
      };
      // 先定域再建树：上级菜单树按当前域的裁剪，顺序不能反
      await setupMenuSelect();
    } else if (id) {
      if (update) {
        // 先取详情再建树：上级菜单树按详情里的域裁剪，顺序不能反（否则 biz 菜单会拿到 admin 树）
        const record = await menuInfo(id);
        formData.value = {
          ...getDefaultValues(record.domain ?? defaultDomain),
          ...record,
        };
      } else {
        // 子菜单不能跨域：默认域跟随父行
        formData.value = {
          ...getDefaultValues(defaultDomain),
          parentId: id,
        };
      }
      await setupMenuSelect();
    } else {
      formData.value = getDefaultValues(defaultDomain);
      // 加载菜单树选择
      await setupMenuSelect();
    }
    await markInitialized();

    drawerApi.drawerLoading(false);
    loading.value = false;
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    await formInstance.value?.validate();

    // 有值 json校验失败
    if (queryParamJsonRef.value?.jsonEditor?.validate()) {
      window.message.warning(t('pages.system.menu.rules.queryParamInvalid'));
      return;
    }
    if (extJsonRef.value?.jsonEditor?.validate()) {
      window.message.warning(t('pages.system.menu.rules.extInvalid'));
      return;
    }

    const data = cloneDeep(formData.value);
    await (isUpdate.value ? menuUpdate(data) : menuAdd(data));
    resetInitialized();
    emit('reload', formData.value.domain);
    drawerApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  menuTreeData.value = [];
  resetInitialized();
}

function handleMenuTypeChange() {
  (formInstance.value as any)?.clearValidate?.();
}

function handleDomainChange() {
  if (formData.value.domain !== 'biz') {
    formData.value.businessAppId = undefined;
    formData.value.mobile = false;
  }
  // 切域后上级菜单树必须重载：另一域的节点不可作为父级
  formData.value.parentId = 0;
  void setupMenuSelect();
}

type JsonEditorVueRef = { jsonEditor: { validate: () => object | undefined } };
const queryParamJsonRef = ref<JsonEditorVueRef>();
const extJsonRef = ref<JsonEditorVueRef>();
const jsonEditorMode: any = 'text';

const { copy } = useClipboard({ legacy: true });
async function handleCopyConfig() {
  await formInstance.value?.validate();
  const data = cloneDeep(formData.value);
  await copy(JSON.stringify(data));
  window.message.success(t('pages.system.menu.copySuccess'));
}
</script>

<template>
  <BasicDrawer :title="title" :size="600">
    <Skeleton active v-if="loading" />
    <Form
      class="system-menu-form"
      ref="formInstance"
      :model="formData"
      :label-col="FORM_LABEL_COL"
      v-show="!loading"
    >
      <FormItem
        :label="$t('pages.system.menu.parent')"
        name="parentId"
        :rules="formRules.parentId"
      >
        <TreeSelect
          class="w-full"
          :field-names="{ label: 'menuName', value: 'menuId' }"
          :get-popup-container="getPopupContainer"
          :list-height="300"
          show-search
          :tree-data="menuTreeData"
          :tree-default-expanded-keys="[0]"
          :tree-line="{ showLeafIcon: false }"
          tree-node-filter-prop="menuName"
          tree-node-label-prop="fullName"
          v-model:value="formData.parentId"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.menu.menuType')" name="menuType">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="menuTypeOptions"
          v-model:value="formData.menuType"
          @change="handleMenuTypeChange"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.domain')"
        name="domain"
        :rules="formRules.domain"
        :tooltip="formTooltips.domain"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="domainOptions"
          v-model:value="formData.domain"
          @change="handleDomainChange"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton && formData.domain === 'biz'"
        :label="$t('pages.system.menu.businessApp')"
        name="businessAppId"
        :tooltip="formTooltips.businessAppId"
      >
        <Input
          allow-clear
          class="w-full"
          disabled
          v-model:value="formData.businessAppId"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton && formData.domain === 'biz'"
        :label="$t('pages.system.menu.appEntry')"
        name="mobile"
        :tooltip="formTooltips.mobile"
      >
        <Checkbox v-model:checked="formData.mobile">
          {{ $t('pages.system.menu.mobileAllow') }}
        </Checkbox>
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.icon')"
        name="icon"
        :tooltip="formTooltips.icon"
      >
        <IconPicker
          v-model="formData.icon"
          :placeholder="$t('pages.system.menu.iconPlaceholder')"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.menu.name')"
        name="menuName"
        :rules="formRules.menuName"
        :tooltip="formTooltips.menuName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.menuName" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.menu.i18nKey')"
        name="i18nKey"
        :tooltip="formTooltips.i18nKey"
      >
        <Input
          allow-clear
          class="w-full"
          placeholder="menu.system.user"
          v-model:value="formData.i18nKey"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.menu.orderNum')"
        name="orderNum"
        :rules="formRules.orderNum"
        :tooltip="formTooltips.orderNum"
      >
        <InputNumber
          class="w-full"
          v-model:value="formData.orderNum"
          :style="{ width: '100%' }"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.path')"
        name="path"
        :rules="formRules.path"
        :tooltip="formTooltips.path"
      >
        <Input
          allow-clear
          class="w-full"
          :placeholder="pathPlaceholder"
          v-model:value="formData.path"
        />
      </FormItem>
      <FormItem
        v-if="showMenu"
        :label="$t('pages.system.menu.component')"
        name="component"
        :rules="formRules.component"
        :tooltip="formTooltips.component"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="formData.isFrame === '0'"
          v-model:value="formData.component"
        />
      </FormItem>
      <FormItem
        v-if="showMenu"
        :label="$t('pages.system.menu.activeMenu')"
        name="activeMenu"
        :tooltip="formTooltips.activeMenu"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="/^https?:\/\//.test(formData.path ?? '')"
          v-model:value="formData.activeMenu"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.isFrame')"
        name="isFrame"
        :tooltip="formTooltips.isFrame"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_YES_NO)"
          v-model:value="formData.isFrame"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.isVisible')"
        name="visible"
        :tooltip="formTooltips.visible"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_SHOW_HIDE)"
          v-model:value="formData.visible"
        />
      </FormItem>
      <FormItem
        v-if="showNotButton"
        :label="$t('pages.system.menu.status')"
        name="status"
        :tooltip="formTooltips.status"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
      <FormItem
        v-if="showMenuOrButton"
        :label="$t('pages.system.menu.perms')"
        name="perms"
        :tooltip="formTooltips.perms"
      >
        <Input allow-clear class="w-full" v-model:value="formData.perms" />
      </FormItem>
      <FormItem
        v-if="showMenu"
        :label="$t('pages.system.menu.queryParam')"
        name="queryParam"
        :tooltip="formTooltips.queryParam"
      >
        <div class="h-[200px] w-full">
          <JsonEditorVue
            ref="queryParamJsonRef"
            class="h-full"
            v-model="formData.queryParam"
            :mode="jsonEditorMode"
            :main-menu-bar="false"
            :status-bar="false"
            :disabled="formData.isFrame === '0'"
            :placeholder="$t('pages.system.menu.queryParamPlaceholder')"
          />
        </div>
      </FormItem>
      <FormItem
        v-if="showMenu"
        :label="$t('pages.system.menu.isCache')"
        name="isCache"
        :tooltip="formTooltips.isCache"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_YES_NO)"
          v-model:value="formData.isCache"
        />
      </FormItem>
      <FormItem
        v-if="showMenu"
        :label="$t('pages.system.menu.ext')"
        name="ext"
        :tooltip="formTooltips.ext"
      >
        <div class="h-[200px] w-full">
          <JsonEditorVue
            ref="extJsonRef"
            class="h-full"
            v-model="formData.ext"
            :mode="jsonEditorMode"
            :main-menu-bar="false"
            :status-bar="false"
          />
        </div>
      </FormItem>
    </Form>

    <template #prepend-footer>
      <a-button
        v-if="isUpdate"
        class="mr-auto"
        color="green"
        variant="solid"
        @click="handleCopyConfig"
      >
        {{ $t('pages.system.menu.copyConfig') }}
      </a-button>
    </template>
  </BasicDrawer>
</template>

<style lang="scss">
div.jse-main {
  /* stylelint-disable-next-line selector-class-pattern */
  .ͼ1 .cm-gutter-lint {
    width: 0;
  }
}
</style>
