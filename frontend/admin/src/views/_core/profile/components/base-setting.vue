<script setup lang="ts">
import type { ID } from '@/api/common';
import type { UserProfile } from '@/api/system/profile/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { h, onMounted, ref } from 'vue';

import { userProfileUpdate } from '@/api/system/profile';
import { FormInput as Input } from '@/components/global/form';
import { useAuthStore, useUserStore } from '@/stores';
import { getDictOptions } from '@/utils/dict';
import { SaveOutlined } from '@antdv-next/icons';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Form, FormItem, RadioGroup } from 'antdv-next';
import { pick } from 'lodash-es';

import { emitter } from '../mitt';

const props = defineProps<{ profile: UserProfile }>();

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const userStore = useUserStore();
const authStore = useAuthStore();

interface FormData {
  email?: string;
  nickName?: string;
  phoneNumber?: string;
  sex?: string;
  userId?: ID;
}

function getDefaultValues(): FormData {
  return {
    email: '',
    nickName: '',
    phoneNumber: '',
    sex: '0',
    userId: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const submitLoading = ref(false);

const formRules = ref<AntdFormRules<FormData>>({
  email: [
    {
      message: t('pages.core.profile.emailRule'),
      required: true,
      type: 'email',
    },
  ],
  nickName: [{ message: t('pages.core.profile.nicknameRule'), required: true }],
  phoneNumber: [
    {
      message: t('pages.core.profile.phoneRule'),
      pattern: /^1[3-9]\d{9}$/,
      required: true,
    },
  ],
  sex: [{ message: t('pages.core.profile.sexRule'), required: true }],
});

async function handleSubmit() {
  try {
    submitLoading.value = true;
    await formInstance.value?.validate();
    await userProfileUpdate(formData.value);
    // 更新store
    const userInfo = await authStore.fetchUserInfo({ resetDictCache: false });
    userStore.setUserInfo(userInfo);
    // 左边reload
    emitter.emit('updateProfile');
  } catch (error) {
    console.error(error);
  } finally {
    submitLoading.value = false;
  }
}

onMounted(() => {
  const data = pick(props.profile.user, [
    'userId',
    'nickName',
    'email',
    'phoneNumber',
    'sex',
  ]);
  formData.value = {
    ...getDefaultValues(),
    ...data,
  };
});

const options = getDictOptions(DictEnum.SYS_USER_GENDER);
</script>

<template>
  <div class="mt-4 w-full max-w-[560px] px-4">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem name="userId" hidden>
        <Input v-model:value="formData.userId" />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.nickname')"
        name="nickName"
        :rules="formRules.nickName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.nickName" />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.email')"
        name="email"
        :rules="formRules.email"
      >
        <Input allow-clear class="w-full" v-model:value="formData.email" />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.sex')"
        name="sex"
        :rules="formRules.sex"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="options"
          v-model:value="formData.sex"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.core.profile.phone')"
        name="phoneNumber"
        :rules="formRules.phoneNumber"
      >
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.phoneNumber"
        />
      </FormItem>
      <FormItem>
        <div class="flex items-center justify-end">
          <Button
            :icon="h(SaveOutlined)"
            :loading="submitLoading"
            type="primary"
            @click="handleSubmit"
          >
            {{ $t('pages.core.profile.updateInfo') }}
          </Button>
        </div>
      </FormItem>
    </Form>
  </div>
</template>
