<script setup lang="ts">
import type { SocialBinding, UserProfile } from '@/api';

import { computed, onMounted, ref } from 'vue';

import { getUserProfile, listSocialBindings, unbindSocial } from '@/api';
import {
  Avatar,
  Button,
  Card,
  Descriptions,
  DescriptionsItem,
  Empty,
  message,
  Popconfirm,
  Spin,
  Tag,
} from 'antdv-next';

const profile = ref<UserProfile>();
const user = computed(() => profile.value?.user);
const bindings = ref<SocialBinding[]>([]);
const profileError = ref('');
const bindingError = ref('');
const loadingProfile = ref(false);
const loadingBindings = ref(false);
const unbindingIds = ref<string[]>([]);
let bindingLoadSequence = 0;

const sourceNames: Record<string, string> = {
  github: 'GitHub',
  gitee: 'Gitee',
  wechat_open: '微信',
  wechat_enterprise: '企业微信',
  qq: 'QQ',
  weibo: '微博',
  dingtalk: '钉钉',
  feishu: '飞书',
  xiaomi: '小米',
  twitter: 'Twitter',
};

function genderLabel(value?: string) {
  return { '0': '男', '1': '女', '2': '未知' }[value ?? ''] ?? '未知';
}

function sourceLabel(value?: string) {
  return (value && sourceNames[value]) || value || '第三方账号';
}

async function loadProfile() {
  loadingProfile.value = true;
  profileError.value = '';
  try {
    profile.value = await getUserProfile();
  } catch (error) {
    console.error(error);
    profileError.value = '个人资料加载失败，请稍后重试。';
  } finally {
    loadingProfile.value = false;
  }
}

async function loadBindings() {
  if (unbindingIds.value.length > 0) {
    return;
  }
  const sequence = ++bindingLoadSequence;
  loadingBindings.value = true;
  bindingError.value = '';
  try {
    const result = await listSocialBindings();
    if (sequence !== bindingLoadSequence) {
      return;
    }
    bindings.value = result;
  } catch (error) {
    if (sequence !== bindingLoadSequence) {
      return;
    }
    console.error(error);
    bindingError.value = '渠道绑定状态加载失败，请稍后重试。';
  } finally {
    if (sequence === bindingLoadSequence) {
      loadingBindings.value = false;
    }
  }
}

async function handleUnbind(binding: SocialBinding) {
  bindingLoadSequence++;
  loadingBindings.value = false;
  unbindingIds.value = [...unbindingIds.value, binding.id];
  try {
    await unbindSocial(binding.id);
    bindings.value = bindings.value.filter((item) => item.id !== binding.id);
    message.success('已取消渠道绑定。');
  } catch (error) {
    console.error(error);
    message.error('取消渠道绑定失败，请稍后重试。');
  } finally {
    unbindingIds.value = unbindingIds.value.filter((id) => id !== binding.id);
  }
}

onMounted(() => {
  void loadProfile();
  void loadBindings();
});
</script>

<template>
  <div class="flex flex-col gap-6 p-4 lg:p-6">
    <h1 class="m-0 text-2xl font-semibold">个人中心</h1>

    <Card title="基本信息">
      <Spin :spinning="loadingProfile">
        <Empty v-if="profileError" :description="profileError" />
        <Empty
          v-else-if="!loadingProfile && !user"
          description="个人资料暂不可用"
        />
        <template v-else-if="user">
          <div class="mb-5 flex items-center gap-4">
            <Avatar :size="64" :src="user.avatarUrl" :alt="user.nickName">
              {{ user.nickName?.charAt(0) || user.userName?.charAt(0) }}
            </Avatar>
            <div>
              <div class="text-lg font-semibold">
                {{ user.nickName || user.userName }}
              </div>
              <div class="text-[var(--ant-color-text-secondary)]">
                {{ user.deptName || '未设置部门' }}
              </div>
            </div>
          </div>
          <Descriptions bordered :column="{ xs: 1, sm: 2 }">
            <DescriptionsItem label="账号">
              {{ user.userName || '未设置' }}
            </DescriptionsItem>
            <DescriptionsItem label="昵称">
              {{ user.nickName || '未设置' }}
            </DescriptionsItem>
            <DescriptionsItem label="邮箱">
              {{ user.email || '未设置' }}
            </DescriptionsItem>
            <DescriptionsItem label="手机号码">
              {{ user.phoneNumber || '未设置' }}
            </DescriptionsItem>
            <DescriptionsItem label="性别">
              {{ genderLabel(user.gender) }}
            </DescriptionsItem>
            <DescriptionsItem label="部门">
              {{ user.deptName || '未设置' }}
            </DescriptionsItem>
            <DescriptionsItem label="最后登录时间">
              {{ user.loginDate || '暂无记录' }}
            </DescriptionsItem>
            <DescriptionsItem label="用户 ID">
              {{ user.userId }}
            </DescriptionsItem>
          </Descriptions>
          <div class="mt-4 flex flex-wrap gap-2">
            <Tag v-if="profile?.roleGroup" color="blue">
              角色：{{ profile?.roleGroup }}
            </Tag>
            <Tag v-if="profile?.postGroup" color="cyan">
              岗位：{{ profile?.postGroup }}
            </Tag>
          </div>
        </template>
      </Spin>
    </Card>

    <Card title="渠道绑定">
      <template #extra>
        <Button
          type="link"
          size="small"
          :disabled="loadingBindings || unbindingIds.length > 0"
          @click="loadBindings"
        >
          刷新
        </Button>
      </template>
      <Spin :spinning="loadingBindings">
        <Empty v-if="bindingError" :description="bindingError" />
        <Empty
          v-else-if="!loadingBindings && bindings.length === 0"
          description="暂未绑定第三方账号"
        />
        <div
          v-for="binding in bindings"
          :key="binding.id"
          class="flex flex-col gap-3 border-b border-[var(--ant-color-border-secondary)] py-4 last:border-b-0 sm:flex-row sm:items-center sm:justify-between"
        >
          <div class="flex min-w-0 items-center gap-3">
            <Tag>{{ sourceLabel(binding.source) }}</Tag>
            <div class="min-w-0">
              <div class="truncate font-medium">
                {{
                  binding.nickName ||
                  binding.userName ||
                  binding.email ||
                  '已绑定'
                }}
              </div>
              <div
                class="truncate text-sm text-[var(--ant-color-text-secondary)]"
              >
                {{ binding.createTime || '绑定时间未知' }}
              </div>
            </div>
          </div>
          <Popconfirm
            :title="`确认解除${sourceLabel(binding.source)}绑定？`"
            :disabled="unbindingIds.includes(binding.id)"
            @confirm="handleUnbind(binding)"
          >
            <Button
              type="link"
              danger
              size="small"
              :loading="unbindingIds.includes(binding.id)"
              :disabled="unbindingIds.includes(binding.id)"
            >
              解除绑定
            </Button>
          </Popconfirm>
        </div>
      </Spin>
    </Card>
  </div>
</template>
