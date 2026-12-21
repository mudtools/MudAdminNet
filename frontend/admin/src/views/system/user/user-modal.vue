<script setup lang="ts">
import type { ID, IDS } from '@/api/common';
import type { DeptTree, User } from '@/api/system/user/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance, SelectProps } from 'antdv-next';

import { computed, onMounted, ref } from 'vue';

import { uploadApi } from '@/api/core/upload';
import { configInfoByKey } from '@/api/system/config';
import { postOptionSelect } from '@/api/system/post';
import { roleOptionSelect } from '@/api/system/role';
import {
  findUserInfo,
  getDeptTree,
  userAdd,
  userStatusChange,
  userUpdate,
} from '@/api/system/user';
import { DeptTreeSelect, useVbenModal } from '@/components';
import { CropperAvatar } from '@/components/cropper';
import {
  FormInput as Input,
  FormInputPassword as InputPassword,
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { preferences } from '@/core/preferences';
import {
  buildUUID,
  cloneDeep,
  getBodyPopupContainer,
  resolveAssetUrl,
} from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { authScopeOptions } from '@/views/system/role/data';
import {
  CHINESE_MOBILE_PATTERN,
  DictEnum,
  FORM_LABEL_COL,
} from '@mud/foundation';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Divider,
  Form,
  FormItem,
  RadioGroup,
  Switch,
  Tag,
} from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? t('pages.common.edit') : t('pages.common.add');
});

type FormData = Partial<User> & {
  password?: string;
  postIds?: IDS;
  roleIds?: string[];
};
type SelectOptions = NonNullable<SelectProps['options']>;

function getDefaultValues(): FormData {
  return {
    avatar: undefined,
    deptId: undefined,
    email: undefined,
    managerId: undefined,
    nickName: '',
    password: '',
    phoneNumber: undefined,
    postIds: [],
    remark: '',
    roleIds: [],
    sex: '0',
    status: '0',
    userId: undefined,
    userName: '',
  };
}

const formData = ref<FormData>(getDefaultValues());

/** 编辑时当前用户的头像 URL（仅用于显示，不随表单提交） */
const currentAvatarUrl = ref('');

/** CropperAvatar 显示用的值：上传后用自己的 base64，否则用已有 URL */
const avatarDisplayValue = computed(() => {
  return (
    resolveAssetUrl(currentAvatarUrl.value) || preferences.app.defaultAvatar
  );
});

/**
 * 头像上传：先上传到 OSS → 拿到 ossId → 存入表单
 */
async function handleAvatarUpload({
  file,
  filename,
}: {
  file: Blob;
  filename: string;
}) {
  const uploadFile = filename
    ? new File([file], filename)
    : new File([file], `${buildUUID()}.png`);

  const result = await uploadApi(uploadFile);
  formData.value.avatar = result.ossId;
  return { url: result.url };
}

const formInstance = ref<FormInstance>();
const deptTreeSelectRef = ref<InstanceType<typeof DeptTreeSelect>>();
/** 正常部门 id 集合：编辑归属停用部门的存量用户时给出提示 */
const usableDeptKeys = ref<Set<string>>(new Set());
const postOptions = ref<SelectOptions>([]);
const roleOptions = ref<SelectOptions>([]);
/** 直属上级候选：走选择器数据源，服务端分页搜索，不再一次性截断拉取 */
const managerSource = createUserSelectorSource({ disableInactive: true });
const postPlaceholder = ref(t('pages.system.user.selectDeptFirst'));
const formRules = computed<AntdFormRules<FormData>>(() => ({
  deptId: [{ required: true, message: t('ui.formRules.selectRequired') }],
  email: [{ message: t('pages.system.user.emailInvalid'), type: 'email' }],
  nickName: [{ required: true, message: t('ui.formRules.required') }],
  password: [
    {
      // 留空时后端回退系统初始密码；仅当初始密码不可用时才强制填写
      required: !isUpdate.value && !defaultPassword.value,
      message: t('ui.formRules.required'),
    },
  ],
  phoneNumber: [
    {
      message: t('pages.system.user.phoneInvalid'),
      pattern: CHINESE_MOBILE_PATTERN,
    },
  ],
  userName: [{ required: true, message: t('ui.formRules.required') }],
}));

/** 角色值 → 数据范围：选中态只显示角色名，权限标签仅在下拉项渲染 */
const roleScopeMap = new Map<string, string>();

function getRoleScopeTag(value: string) {
  return authScopeOptions.find(
    (item) => item.value === roleScopeMap.get(value),
  );
}

/** 拉取全部正常部门 id，用于判定当前归属是否已失效（候选里没有即不可选） */
async function loadUsableDeptKeys() {
  const tree = await getDeptTree({ status: '0' });
  const keys = new Set<string>();
  const walk = (nodes: DeptTree[] = []) => {
    for (const node of nodes) {
      keys.add(String(node.id));
      if (node.children?.length) {
        walk(node.children);
      }
    }
  };
  walk(tree ?? []);
  usableDeptKeys.value = keys;
}

const showDeptDisabledTip = computed(() => {
  const deptId = formData.value.deptId;
  return (
    usableDeptKeys.value.size > 0 &&
    deptId !== undefined &&
    !usableDeptKeys.value.has(String(deptId))
  );
});

/**
 * 岗位的加载
 */
async function setupPostOptions(deptId: ID) {
  const postListResp = await postOptionSelect(deptId);
  postOptions.value = postListResp.map((item) => ({
    label: item.postName,
    value: item.postId,
  }));
  postPlaceholder.value =
    postOptions.value.length > 0
      ? t('pages.system.user.postPlaceholder')
      : t('pages.system.user.noPost');
}

async function handleDeptSelect(deptId: ID) {
  /** 根据部门ID加载岗位 */
  await setupPostOptions(deptId);
  /** 变化后需要重新选择岗位 */
  formData.value.postIds = [];
}

const defaultPassword = ref('');

/** 初始密码只用于校验与占位提示，不回填明文到输入框（后端留空即回退该密码） */
async function ensureDefaultPassword() {
  if (defaultPassword.value) {
    return;
  }
  const password = await configInfoByKey('sys.user.initPassword');
  if (password) {
    defaultPassword.value = password;
  }
}

onMounted(ensureDefaultPassword);

function customFormValueGetter() {
  // 状态在标题栏即时保存，不纳入"未保存修改"判定
  return JSON.stringify({ ...formData.value, status: undefined });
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
      // 需要重置岗位选择
      postOptions.value = [];
      postPlaceholder.value = t('pages.system.user.selectDeptFirst');
      return null;
    }
    modalApi.modalLoading(true);

    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    // 编辑时加载用户详情；新增时只加载可选角色，避免请求不存在的根路径
    const { postIds, posts, roleIds, roles, user } = id
      ? await findUserInfo(id)
      : {
          postIds: [],
          posts: [],
          roleIds: [],
          roles: await roleOptionSelect(),
          user: undefined,
        };
    postOptions.value = (posts ?? []).map((item) => ({
      label: item.postName,
      value: item.postId,
    }));
    roleScopeMap.clear();
    roleOptions.value = roles.map((item) => {
      if (item.dataScope) {
        roleScopeMap.set(String(item.roleId), item.dataScope);
      }
      return {
        // label 必须是纯文本：多选选中态直接取 label，VNode 会渲染成错误文案
        label: item.roleName,
        title: item.roleName,
        value: String(item.roleId),
      };
    });

    // 初始密码及用户相关操作并行处理
    const promises: Promise<unknown>[] = [ensureDefaultPassword()];
    // 部门可能在其它页面被增删：模态框常驻时每次打开重新拉取（未挂载则由组件首选加载）
    if (deptTreeSelectRef.value) {
      promises.push(deptTreeSelectRef.value.reload());
    }
    if (user) {
      currentAvatarUrl.value = user.avatarUrl ?? '';
      formData.value = {
        ...getDefaultValues(),
        ...user,
        // avatar 只在用户上传新头像后才赋值 ossId，编辑时不预填 URL
        avatar: undefined,
        postIds: postIds ?? [],
        roleIds: roleIds ?? [],
      };
      // 更新时不会触发onSelect 需要手动调用
      promises.push(setupPostOptions(user.deptId));
      promises.push(loadUsableDeptKeys());
    }
    // 并行处理 重构后会带来10-50ms的优化
    await Promise.all(promises);
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

/** 标题栏状态开关：编辑态即时保存，不随表单提交 */
const statusChanging = ref(false);

async function handleStatusChange(checked: boolean) {
  const { userId } = formData.value;
  if (!userId) {
    return;
  }
  const status = checked ? '0' : '1';
  statusChanging.value = true;
  try {
    await userStatusChange({ status, userId });
    formData.value.status = status;
    emit('reload');
  } catch (error) {
    // 失败保持原状态（开关受控于 formData.status），错误提示由请求层统一给出
    console.error(error);
  } finally {
    statusChanging.value = false;
  }
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? userUpdate(data) : userAdd(data));
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  formData.value = getDefaultValues();
  currentAvatarUrl.value = '';
  usableDeptKeys.value = new Set();
  formInstance.value?.resetFields();
  postOptions.value = [];
  roleOptions.value = [];
  roleScopeMap.clear();
  postPlaceholder.value = t('pages.system.user.selectDeptFirst');
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" width="800">
    <template #title>
      <div class="flex items-center gap-2">
        <span>{{ title }}</span>
        <template v-if="isUpdate">
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.system.user.accountStatus') }}
          </span>
          <Switch
            size="small"
            :checked="formData.status === '0'"
            :loading="statusChanging"
            @change="handleStatusChange"
          />
        </template>
      </div>
    </template>
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <Alert
        v-if="showDeptDisabledTip"
        class="mb-4"
        :message="$t('pages.system.user.deptDisabledTip')"
        show-icon
        type="warning"
      />
      <FormItem name="userId" hidden>
        <Input v-model:value="formData.userId" />
      </FormItem>
      <!-- 头像与基础资料同处首屏，避免头像独占一整行造成大片留白 -->
      <div class="flex flex-col gap-4 sm:flex-row sm:items-start sm:gap-6">
        <div class="flex shrink-0 flex-col items-center gap-1.5">
          <CropperAvatar
            :show-btn="false"
            :upload-api="handleAvatarUpload"
            :value="avatarDisplayValue"
            width="72"
          />
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.system.user.clickToChange') }}
          </span>
        </div>
        <div class="grid flex-1 grid-cols-1 gap-x-4 sm:grid-cols-2">
          <FormItem
            :label="$t('pages.system.user.account')"
            name="userName"
            :rules="formRules.userName"
          >
            <Input
              allow-clear
              class="w-full"
              :disabled="isUpdate"
              v-model:value="formData.userName"
            />
          </FormItem>
          <FormItem
            v-if="!isUpdate"
            :label="$t('pages.system.user.password')"
            name="password"
            :rules="formRules.password"
          >
            <InputPassword
              allow-clear
              class="w-full"
              :placeholder="
                defaultPassword
                  ? $t('pages.system.user.defaultPasswordPlaceholder')
                  : $t('pages.system.user.passwordPlaceholder')
              "
              v-model:value="formData.password"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.system.user.nickname')"
            name="nickName"
            :rules="formRules.nickName"
          >
            <Input
              allow-clear
              class="w-full"
              v-model:value="formData.nickName"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.system.user.phone')"
            name="phoneNumber"
            :rules="formRules.phoneNumber"
          >
            <Input
              allow-clear
              class="w-full"
              v-model:value="formData.phoneNumber"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.system.user.email')"
            name="email"
            :rules="formRules.email"
          >
            <Input allow-clear class="w-full" v-model:value="formData.email" />
          </FormItem>
        </div>
      </div>

      <Divider title-placement="left">
        {{ $t('pages.system.user.orgAndPermission') }}
      </Divider>
      <div class="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
        <FormItem
          :label="$t('pages.system.user.dept')"
          name="deptId"
          :rules="formRules.deptId"
        >
          <DeptTreeSelect
            ref="deptTreeSelectRef"
            :api="() => getDeptTree({ status: '0' })"
            :placeholder="$t('pages.system.user.deptPlaceholder')"
            v-model:value="formData.deptId"
            @select="handleDeptSelect"
          />
        </FormItem>
        <FormItem :label="$t('pages.system.user.post')" name="postIds">
          <Select
            allow-clear
            class="w-full"
            :disabled="postOptions.length === 0"
            :get-popup-container="getBodyPopupContainer"
            mode="multiple"
            option-filter-prop="label"
            option-label-prop="label"
            :options="postOptions"
            :placeholder="postPlaceholder"
            v-model:value="formData.postIds"
          />
        </FormItem>
      </div>
      <FormItem
        :extra="$t('pages.system.user.roleEmptyTip')"
        :label="$t('pages.system.user.role')"
        name="roleIds"
      >
        <Select
          allow-clear
          class="w-full"
          :get-popup-container="getBodyPopupContainer"
          mode="multiple"
          option-filter-prop="title"
          option-label-prop="title"
          :options="roleOptions"
          :placeholder="$t('pages.system.user.selectPlaceholder')"
          v-model:value="formData.roleIds"
        >
          <template #optionRender="{ option }">
            <div class="flex items-center gap-[6px]">
              <span>{{ option.label }}</span>
              <Tag
                v-if="getRoleScopeTag(String(option.value))"
                :color="getRoleScopeTag(String(option.value))?.color"
              >
                {{ $t(getRoleScopeTag(String(option.value))?.label ?? '') }}
              </Tag>
            </div>
          </template>
        </Select>
      </FormItem>
      <FormItem
        :tooltip="$t('pages.system.user.managerTip')"
        :label="$t('pages.system.user.manager')"
        name="managerId"
      >
        <SelectorField
          :columns="userSelectorColumns(t)"
          :exclude-keys="formData.userId ? [String(formData.userId)] : []"
          :labels="userSelectorLabels(t)"
          :model-value="
            formData.managerId ? String(formData.managerId) : undefined
          "
          :placeholder="$t('pages.system.user.managerPlaceholder')"
          :source="managerSource"
          :status-options="userStatusOptions(t)"
          :title="$t('pages.system.user.manager')"
          @update:model-value="
            (value) =>
              (formData.managerId = Array.isArray(value) ? value[0] : value)
          "
        />
      </FormItem>

      <Divider title-placement="left">
        {{ $t('pages.system.user.otherInfo') }}
      </Divider>
      <div class="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
        <FormItem :label="$t('pages.system.user.sex')" name="sex">
          <RadioGroup
            button-style="solid"
            option-type="button"
            :options="getDictOptions(DictEnum.SYS_USER_GENDER)"
            v-model:value="formData.sex"
          />
        </FormItem>
        <FormItem :label="$t('pages.system.user.remark')" name="remark">
          <TextArea
            :rows="3"
            allow-clear
            class="w-full"
            v-model:value="formData.remark"
          />
        </FormItem>
      </div>
    </Form>
  </BasicModal>
</template>
