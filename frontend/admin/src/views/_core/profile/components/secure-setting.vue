<script setup lang="ts">
import type { UpdatePasswordParam } from '@/api/system/profile/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { h, ref } from 'vue';

import { userUpdatePassword } from '@/api/system/profile';
import { FormInputPassword as InputPassword } from '@/components/global/form';
import { useAuthStore } from '@/stores';
import { LockOutlined } from '@antdv-next/icons';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Form, FormItem } from 'antdv-next';
import { omit } from 'lodash-es';

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

interface FormData extends UpdatePasswordParam {
  confirmPassword?: string;
}

function getDefaultValues(): FormData {
  return {
    confirmPassword: '',
    newPassword: '',
    oldPassword: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const submitLoading = ref(false);
const authStore = useAuthStore();

const passwordRules = [
  { message: t('pages.core.profile.secure.passwordMinLength'), min: 5 },
  { message: t('pages.core.profile.secure.passwordMaxLength'), max: 20 },
];

const formRules = ref<AntdFormRules<FormData>>({
  confirmPassword: [
    {
      message: t('pages.core.profile.secure.confirmPasswordRule'),
      required: true,
    },
    ...passwordRules,
    {
      validator: async (_rule: any, value: any) => {
        if (value !== formData.value.newPassword) {
          throw new Error(t('pages.core.profile.secure.passwordMismatch'));
        }
        return;
      },
    },
  ],
  newPassword: [
    { message: t('pages.core.profile.secure.newPasswordRule'), required: true },
    ...passwordRules,
    {
      validator: async (_rule: any, value: any) => {
        if (value === formData.value.oldPassword) {
          throw new Error(t('pages.core.profile.secure.passwordSame'));
        }
        return;
      },
    },
  ],
  oldPassword: [
    { message: t('pages.core.profile.secure.oldPasswordRule'), required: true },
    ...passwordRules,
  ],
});

async function handleSubmit() {
  await formInstance.value?.validate();
  window.modal.confirm({
    content: t('pages.core.profile.secure.confirmChange'),
    onOk: async () => {
      try {
        submitLoading.value = true;
        const data = omit(formData.value, [
          'confirmPassword',
        ]) as UpdatePasswordParam;
        await userUpdatePassword(data);
        await authStore.logout(true);
      } catch (error) {
        console.error(error);
      } finally {
        submitLoading.value = false;
      }
    },
    title: t('pages.common.tip'),
  });
}
</script>

<template>
  <div class="mt-4 w-full max-w-[560px] px-4">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        :label="$t('pages.core.profile.secure.oldPassword')"
        name="oldPassword"
        :rules="formRules.oldPassword"
      >
        <InputPassword class="w-full" v-model:value="formData.oldPassword" />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.secure.newPassword')"
        name="newPassword"
        :rules="formRules.newPassword"
      >
        <InputPassword class="w-full" v-model:value="formData.newPassword" />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.secure.confirmPassword')"
        name="confirmPassword"
        :rules="formRules.confirmPassword"
      >
        <InputPassword
          class="w-full"
          v-model:value="formData.confirmPassword"
        />
      </FormItem>
      <FormItem>
        <div class="flex items-center justify-end">
          <Button
            :icon="h(LockOutlined)"
            :loading="submitLoading"
            type="primary"
            @click="handleSubmit"
          >
            {{ $t('pages.core.profile.secure.changePassword') }}
          </Button>
        </div>
      </FormItem>
    </Form>
  </div>
</template>
