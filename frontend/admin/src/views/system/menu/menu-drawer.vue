<script setup lang="ts">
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
import { $t } from '@/locales';
import { addFullName, cloneDeep, getPopupContainer, listToTree } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL, MENU_DOMAINS } from '@mud/foundation';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { useClipboard } from '@vueuse/core';
import { Checkbox, Form, FormItem, RadioGroup, Skeleton } from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

import { menuTypeOptions } from './data';

interface ModalProps {
  /** 新增时的默认域（跟随当前页签或父行），缺省管理端 */
  domain?: string;
  id?: number | string;
  record?: FormData;
  update?: boolean;
}

/** 保存后回传该记录所属域，供列表按域落位 */
const emit = defineEmits<{ reload: [domain?: string] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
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
const domainOptions = [
  { label: '平台管理端', value: 'admin' },
  { label: '业务端 / APP', value: 'biz' },
];
const pathPlaceholder = computed(() => {
  return formData.value.isFrame === '0'
    ? '填写链接地址http(s)://  使用新页面打开'
    : '填写`路由地址`或者`链接地址`  链接默认使用内部iframe内嵌打开';
});

const formTooltips = {
  activeMenu:
    '适用于隐藏菜单, 用于打开隐藏菜单时 左侧激活的菜单 如: /system/oss-config/index',
  businessAppId: '业务应用归属请在“业务应用目录”中维护',
  component: '填写./src/views下的组件路径, 如system/menu/index',
  domain: '正式菜单域；按钮继承上级菜单边界',
  mobile: '允许业务域菜单进入 APP 待办与消息导航',
  ext: 'vben5支持的路由meta参数 json格式',
  icon: '从系统图标库选择，留空则不显示图标',
  isCache: '路由的keepAlive属性',
  isFrame:
    '外链为http(s)://开头\n选择否时, 使用iframe从内部打开页面, 否则新窗口打开',
  i18nKey: '内置菜单词条键，如 menu.system.user；自定义菜单留空则直接显示中文菜单名',
  menuName: '中文展示名；自定义菜单直接填写中文即可',
  orderNum: '排序, 数字越小越靠前',
  path: '路由地址不带/, 如: menu, user\n链接为http(s)://开头\n链接默认使用内部iframe打开, 可通过{是否外链}控制打开方式',
  perms: '控制器中定义的权限字符\n如: @SaCheckPermission("system:user:import")',
  queryParam: 'vue-router中的query属性\n如{"name": "xxx", "age": 16}',
  status: '停用后不会出现在菜单栏, 也无法访问',
  visible: '隐藏后不会出现在菜单栏, 但仍然可以访问',
};

const formRules = computed<AntdFormRules<FormData>>(() => ({
  component:
    formData.value.path && !/^https?:\/\//.test(formData.value.path)
      ? [
          { message: '非链接时必填组件路径', required: true },
          {
            validator: async (_rule, value) => {
              if (value && (value.startsWith('/') || value.endsWith('/'))) {
                throw new Error('组件路径开头/末尾不需要带/');
              }
            },
          },
        ]
      : [],
  domain: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  menuName: [{ required: true, message: $t('ui.formRules.required') }],
  orderNum: [{ required: true, message: $t('ui.formRules.required') }],
  parentId: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  path:
    formData.value.isFrame === '0'
      ? [
          { message: '请输入链接地址', required: true },
          { message: '请输入正确的链接地址', pattern: /^https?:\/\// },
        ]
      : [
          { message: '请输入路由地址', required: true },
          {
            validator: async (_rule, value) => {
              if (value && value.startsWith('/')) {
                throw new Error('路由地址不需要带/');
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
    item.menuName = $t(item.i18nKey || item.menuName);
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
      menuName: $t('menu.root'),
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
      window.message.warning(`路由参数 json 校验失败`);
      return;
    }
    if (extJsonRef.value?.jsonEditor?.validate()) {
      window.message.warning(`扩展路由Meta参数 json 校验失败`);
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
  window.message.success('已复制当前配置json');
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
      <FormItem label="上级菜单" name="parentId" :rules="formRules.parentId">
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
      <FormItem label="菜单类型" name="menuType">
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
        label="所属域"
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
        label="业务应用"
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
        label="APP入口"
        name="mobile"
        :tooltip="formTooltips.mobile"
      >
        <Checkbox v-model:checked="formData.mobile">允许移动端访问</Checkbox>
      </FormItem>
      <FormItem
        v-if="showNotButton"
        label="菜单图标"
        name="icon"
        :tooltip="formTooltips.icon"
      >
        <IconPicker v-model="formData.icon" placeholder="选择菜单图标" />
      </FormItem>
      <FormItem
        label="菜单名称"
        name="menuName"
        :rules="formRules.menuName"
        :tooltip="formTooltips.menuName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.menuName" />
      </FormItem>
      <FormItem
        label="国际化键"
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
        label="显示排序"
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
        label="路由地址"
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
        label="组件路径"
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
        label="菜单激活"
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
        label="是否外链"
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
        label="是否显示"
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
        label="菜单状态"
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
        label="权限标识"
        name="perms"
        :tooltip="formTooltips.perms"
      >
        <Input allow-clear class="w-full" v-model:value="formData.perms" />
      </FormItem>
      <FormItem
        v-if="showMenu"
        label="路由参数"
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
            placeholder="必须为json字符串格式"
          />
        </div>
      </FormItem>
      <FormItem
        v-if="showMenu"
        label="是否缓存"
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
        label="路由meta"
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
        复制配置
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
