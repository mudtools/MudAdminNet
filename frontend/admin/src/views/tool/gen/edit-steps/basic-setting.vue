<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Column, GenInfo } from '@/api/tool/gen/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance, SelectProps } from 'antdv-next';

import type { Ref } from 'vue';

import { inject, onMounted, ref } from 'vue';

import { menuList } from '@/api/system/menu';
import {
  FormInput as Input,
  FormSelect as Select,
  FormTextArea as Textarea,
  FormTreeSelect as TreeSelect,
} from '@/components/global/form';
import { $t } from '@/locales';
import { addFullName, getPopupContainer, listToTree } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Col,
  Divider,
  Form,
  FormItem,
  RadioGroup,
  Row,
  Switch,
} from 'antdv-next';

/**
 * 从父组件注入
 */
const genInfoData = inject('genInfoData') as Ref<GenInfo['info']>;

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

type SelectOptions = NonNullable<SelectProps['options']>;

interface FormData {
  businessName?: string;
  className?: string;
  enableExport?: boolean;
  enableSort?: boolean;
  enableStatus?: boolean;
  enableUnique?: boolean;
  frontendType?: string;
  functionAuthor?: string;
  functionName?: string;
  moduleName?: string;
  packageName?: string;
  parentMenuId?: ID;
  popupComponent?: string;
  remark?: string;
  sortField?: string;
  statusField?: string;
  tableComment?: string;
  tableName?: string;
  tplCategory?: string;
  treeAncestorsField?: string;
  treeCode?: string;
  treeName?: string;
  treeOrderField?: string;
  treeParentCode?: string;
  treeRootValue?: string;
  uniqueFields?: string[];
}

function getDefaultValues(): FormData {
  return {
    enableExport: true,
    enableSort: false,
    enableStatus: false,
    enableUnique: false,
    frontendType: 'vue',
    popupComponent: 'modal',
    remark: '',
    tplCategory: 'crud',
    treeRootValue: '0',
    uniqueFields: [],
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const columnOptions = ref<SelectOptions>([]);
const sortableColumnOptions = ref<SelectOptions>([]);
const menuTreeData = ref<any[]>([]);

const formRules = ref<AntdFormRules<FormData>>({
  businessName: [{ required: true, message: $t('ui.formRules.required') }],
  className: [{ required: true, message: $t('ui.formRules.required') }],
  frontendType: [
    { message: t('pages.tool.gen.frontendTypeRequired'), required: true },
    {
      message: t('pages.tool.gen.frontendTypePattern'),
      pattern: /^[\w-]+$/,
    },
  ],
  functionAuthor: [{ required: true, message: $t('ui.formRules.required') }],
  functionName: [{ required: true, message: $t('ui.formRules.required') }],
  moduleName: [{ required: true, message: $t('ui.formRules.required') }],
  packageName: [{ required: true, message: $t('ui.formRules.required') }],
  sortField: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  statusField: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  tableComment: [{ required: true, message: $t('ui.formRules.required') }],
  tableName: [{ required: true, message: $t('ui.formRules.required') }],
  tplCategory: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  treeCode: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  treeName: [{ required: true, message: $t('ui.formRules.selectRequired') }],
  treeParentCode: [
    { required: true, message: $t('ui.formRules.selectRequired') },
  ],
  treeRootValue: [{ required: true, message: $t('ui.formRules.required') }],
  uniqueFields: [
    {
      required: true,
      message: $t('ui.formRules.selectRequired'),
      type: 'array',
    },
  ],
});

const tplCategoryOptions = [
  { label: t('pages.tool.gen.tplCategoryCrud'), value: 'crud' },
  { label: t('pages.tool.gen.tplCategoryTree'), value: 'tree' },
];

const frontendTypeOptions = [
  { label: 'Vue', value: 'vue' },
  { label: 'React', value: 'react' },
  { label: 'Bell', value: 'bell' },
];

const popupComponentOptions = [
  { label: t('pages.tool.gen.popupComponentModal'), value: 'modal' },
  { label: t('pages.tool.gen.popupComponentDrawer'), value: 'drawer' },
];

/**
 * 树表需要用到的数据
 */
async function initTreeSelect(columns: Column[]) {
  columnOptions.value = columns.map((item) => {
    const label = `${item.columnName} | ${item.columnComment}`;
    return { label, value: item.columnName };
  });
  sortableColumnOptions.value = columns
    .filter((item) =>
      ['BigDecimal', 'Double', 'Integer', 'LocalDateTime', 'Long'].includes(
        item.javaType,
      ),
    )
    .map((item) => {
      const label = `${item.columnName} | ${item.columnComment}`;
      return { label, value: item.columnName };
    });
}

/**
 * 加载菜单选择
 */
async function initMenuSelect() {
  const list = await menuList();
  // support i18n
  list.forEach((item) => {
    item.menuName = $t(item.menuName);
  });
  const tree = listToTree(list, { id: 'menuId', pid: 'parentId' });
  menuTreeData.value = [
    {
      fullName: $t('menu.root'),
      menuId: 0,
      menuName: $t('menu.root'),
      children: tree,
    },
  ];
  addFullName(menuTreeData.value, 'menuName', ' / ');
}

onMounted(async () => {
  const info = genInfoData.value;
  const options = info.options ? JSON.parse(info.options) : {};
  formData.value = {
    ...getDefaultValues(),
    ...info,
    enableExport: info.enableExport ?? true,
    enableSort: info.enableSort ?? false,
    enableStatus: info.enableStatus ?? false,
    enableUnique: info.enableUnique ?? false,
    frontendType: info.frontendType || 'vue',
    treeRootValue: info.treeRootValue || '0',
    uniqueFields: info.uniqueFields ?? [],
  };
  // 弹出框类型需要手动赋值
  if (info.options) {
    const { popupComponent } = options;
    if (popupComponent) {
      formData.value.popupComponent = popupComponent;
    }
  }
  await Promise.all([initTreeSelect(info.columns), initMenuSelect()]);
});

/**
 * 校验表单
 */
async function validateForm() {
  try {
    await formInstance.value?.validate();
    return true;
  } catch (error) {
    console.error(error);
    return false;
  }
}

/**
 * 获取表单值
 */
async function getFormValues() {
  return { ...formData.value };
}

defineExpose({
  validateForm,
  getFormValues,
});
</script>

<template>
  <Row justify="center">
    <Col v-bind="{ xs: 24, sm: 24, md: 20, lg: 16, xl: 16 }">
      <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
        <Divider title-placement="left">
          {{ $t('pages.tool.gen.basicInfo') }}
        </Divider>
        <div class="grid grid-cols-1 gap-x-4 md:grid-cols-2">
          <FormItem
            :label="$t('pages.tool.gen.tableName')"
            name="tableName"
            :rules="formRules.tableName"
          >
            <Input class="w-full" v-model:value="formData.tableName" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.tableComment')"
            name="tableComment"
            :rules="formRules.tableComment"
          >
            <Input class="w-full" v-model:value="formData.tableComment" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.classNameLabel')"
            name="className"
            :rules="formRules.className"
          >
            <Input class="w-full" v-model:value="formData.className" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.author')"
            name="functionAuthor"
            :rules="formRules.functionAuthor"
          >
            <Input class="w-full" v-model:value="formData.functionAuthor" />
          </FormItem>
        </div>
        <Divider title-placement="left">
          {{ $t('pages.tool.gen.genInfo') }}
        </Divider>
        <div class="grid grid-cols-1 gap-x-4 md:grid-cols-2">
          <FormItem
            :label="$t('pages.tool.gen.tplCategory')"
            name="tplCategory"
            :rules="formRules.tplCategory"
          >
            <Select
              class="w-full"
              :allow-clear="false"
              :get-popup-container="getPopupContainer"
              :options="tplCategoryOptions"
              v-model:value="formData.tplCategory"
            />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeCode')"
            name="treeCode"
            :rules="formRules.treeCode"
            :tooltip="$t('pages.tool.gen.treeCodeExtra')"
          >
            <Select
              class="w-full"
              :get-popup-container="getPopupContainer"
              :options="columnOptions"
              v-model:value="formData.treeCode"
            />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeParentCode')"
            name="treeParentCode"
            :rules="formRules.treeParentCode"
            :tooltip="$t('pages.tool.gen.treeParentCodeExtra')"
          >
            <Select
              class="w-full"
              :allow-clear="false"
              :options="columnOptions"
              v-model:value="formData.treeParentCode"
            />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeName')"
            name="treeName"
            :rules="formRules.treeName"
            :tooltip="$t('pages.tool.gen.treeNameExtra')"
          >
            <Select
              class="w-full"
              :allow-clear="false"
              :options="columnOptions"
              v-model:value="formData.treeName"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.packageName')"
            name="packageName"
            :rules="formRules.packageName"
            :tooltip="$t('pages.tool.gen.packageNameExtra')"
          >
            <Input class="w-full" v-model:value="formData.packageName" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.moduleName')"
            name="moduleName"
            :rules="formRules.moduleName"
          >
            <Input class="w-full" v-model:value="formData.moduleName" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.businessName')"
            name="businessName"
            :rules="formRules.businessName"
          >
            <Input class="w-full" v-model:value="formData.businessName" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.functionName')"
            name="functionName"
            :rules="formRules.functionName"
          >
            <Input class="w-full" v-model:value="formData.functionName" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.parentMenu')"
            name="parentMenuId"
          >
            <TreeSelect
              class="w-full"
              :allow-clear="false"
              :field-names="{ label: 'menuName', value: 'menuId' }"
              :list-height="300"
              :tree-data="menuTreeData"
              :tree-default-expanded-keys="[0]"
              :tree-line="{ showLeafIcon: false }"
              tree-node-label-prop="fullName"
              v-model:value="formData.parentMenuId"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.frontendType')"
            name="frontendType"
            :rules="formRules.frontendType"
          >
            <RadioGroup
              button-style="solid"
              option-type="button"
              :options="frontendTypeOptions"
              v-model:value="formData.frontendType"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.popupComponent')"
            name="popupComponent"
          >
            <RadioGroup
              button-style="solid"
              option-type="button"
              :options="popupComponentOptions"
              v-model:value="formData.popupComponent"
            />
          </FormItem>
        </div>

        <Divider title-placement="left"
          >{{ $t('pages.tool.gen.enhancedOptions') }}-<span
            class="text-red-500"
            >{{ $t('pages.tool.gen.enhancedOptionsTip') }}</span
          ></Divider
        >
        <div class="grid grid-cols-1 gap-x-4 md:grid-cols-2">
          <FormItem
            :label="$t('pages.tool.gen.enableExport')"
            name="enableExport"
          >
            <Switch class="w-fit" v-model:checked="formData.enableExport" />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.enableStatus')"
            name="enableStatus"
          >
            <Switch class="w-fit" v-model:checked="formData.enableStatus" />
          </FormItem>
          <FormItem
            v-if="formData.enableStatus"
            :label="$t('pages.tool.gen.statusField')"
            name="statusField"
            :rules="formRules.statusField"
          >
            <Select
              allow-clear
              class="w-full"
              option-filter-prop="label"
              show-search
              :get-popup-container="getPopupContainer"
              :options="columnOptions"
              v-model:value="formData.statusField"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.enableUnique')"
            name="enableUnique"
          >
            <Switch class="w-fit" v-model:checked="formData.enableUnique" />
          </FormItem>
          <FormItem
            v-if="formData.enableUnique"
            :label="$t('pages.tool.gen.uniqueFields')"
            name="uniqueFields"
            :rules="formRules.uniqueFields"
          >
            <Select
              allow-clear
              class="w-full"
              mode="multiple"
              option-filter-prop="label"
              show-search
              :get-popup-container="getPopupContainer"
              :options="columnOptions"
              v-model:value="formData.uniqueFields"
            />
          </FormItem>
          <FormItem :label="$t('pages.tool.gen.enableSort')" name="enableSort">
            <Switch class="w-fit" v-model:checked="formData.enableSort" />
          </FormItem>
          <FormItem
            v-if="formData.enableSort"
            :label="$t('pages.tool.gen.sortField')"
            name="sortField"
            :rules="formRules.sortField"
          >
            <Select
              allow-clear
              class="w-full"
              option-filter-prop="label"
              show-search
              :get-popup-container="getPopupContainer"
              :options="sortableColumnOptions"
              v-model:value="formData.sortField"
            />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeRootValue')"
            name="treeRootValue"
            :rules="formRules.treeRootValue"
            :tooltip="$t('pages.tool.gen.treeRootValueExtra')"
          >
            <Input class="w-full" v-model:value="formData.treeRootValue" />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeAncestorsField')"
            name="treeAncestorsField"
            :tooltip="$t('pages.tool.gen.treeAncestorsFieldExtra')"
          >
            <Select
              allow-clear
              class="w-full"
              option-filter-prop="label"
              show-search
              :get-popup-container="getPopupContainer"
              :options="columnOptions"
              v-model:value="formData.treeAncestorsField"
            />
          </FormItem>
          <FormItem
            v-if="formData.tplCategory === 'tree'"
            :label="$t('pages.tool.gen.treeOrderField')"
            name="treeOrderField"
            :tooltip="$t('pages.tool.gen.treeOrderFieldExtra')"
          >
            <Select
              allow-clear
              class="w-full"
              option-filter-prop="label"
              show-search
              :get-popup-container="getPopupContainer"
              :options="sortableColumnOptions"
              v-model:value="formData.treeOrderField"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.tool.gen.remark')"
            name="remark"
            class="md:col-span-2"
          >
            <Textarea
              :rows="4"
              class="w-full"
              v-model:value="formData.remark"
            />
          </FormItem>
        </div>
      </Form>
    </Col>
  </Row>
</template>
