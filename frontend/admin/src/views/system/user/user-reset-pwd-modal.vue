<script setup lang="ts">
import type { ResetPwdParam, User } from '@/api/system/user/model';
import type { AntdFormRules } from '@/types/form';
import type { DescriptionsProps, FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { userResetPassword } from '@/api/system/user';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions, Form, FormItem, InputPassword } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const defaultValues: ResetPwdParam = {
  userId: '',
  password: '',
};

const formData = ref<ResetPwdParam>({ ...defaultValues });
const formInstance = ref<FormInstance>();
const formRules = computed<AntdFormRules<ResetPwdParam>>(() => ({
  password: [
    { message: t('pages.system.user.passwordLength'), required: true },
    {
      max: 20,
      message: t('pages.system.user.passwordLength'),
      min: 5,
    },
  ],
}));

const [BasicModal, modalApi] = useVbenModal({
  onClosed: handleClosed,
  onConfirm: handleSubmit,
  onOpenChange: handleOpenChange,
});

const currentUser = ref<null | User>(null);
async function handleOpenChange(open: boolean) {
  if (!open) {
    return null;
  }
  modalApi.modalLoading(true);

  const { record } = modalApi.getData() as { record: User };
  currentUser.value = record;
  formData.value = { ...defaultValues, userId: record.userId };

  modalApi.modalLoading(false);
}

async function handleSubmit() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    await userResetPassword(formData.value);
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  formData.value = { ...defaultValues };
  formInstance.value?.resetFields();
  currentUser.value = null;
}

const items = computed<DescriptionsProps['items']>(() => {
  if (!currentUser.value) {
    return [];
  }
  return [
    { label: t('pages.system.user.userId'), content: currentUser.value.userId },
    {
      label: t('pages.system.user.username'),
      content: currentUser.value.userName,
    },
    {
      label: t('pages.system.user.nickname'),
      content: currentUser.value.nickName,
    },
  ];
});
</script>

<template>
  <BasicModal
    :close-on-click-modal="false"
    :fullscreen-button="false"
    :title="$t('pages.system.user.resetPwdMenu')"
  >
    <div class="flex flex-col gap-[12px]">
      <Descriptions size="small" :column="1" bordered :items="items" />
      <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
        <FormItem
          :label="$t('pages.system.user.newPassword')"
          name="password"
          :rules="formRules.password"
        >
          <InputPassword
            allow-clear
            :maxlength="20"
            :placeholder="$t('pages.system.user.newPasswordPlaceholder')"
            v-model:value="formData.password"
          />
        </FormItem>
      </Form>
    </div>
  </BasicModal>
</template>
