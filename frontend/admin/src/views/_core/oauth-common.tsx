import type { Component, CSSProperties } from 'vue';

import { authBinding, SOCIAL_SOURCES } from '@/api/core/auth';
import { useGlobalLoadingStore } from '@/stores/loading';
import { cn } from '@mud/foundation';
import { VbenIcon } from '@mud/ui/icons';
import { storeToRefs } from 'pinia';

/**
 * @description: oauth登录
 * @param title 标题
 * @param description 描述
 * @param avatar 图标
 * @param color 图标颜色可直接写英文颜色/hex
 */
export interface ListItem {
  title: string;
  description: string;
  avatar?: Component;
  style?: CSSProperties;
}

/**
 * @description: 绑定账号
 * @param source 来源 如gitee github 与后端的social-callback?source=xxx对应
 * @param bound 是否已经绑定
 */
export interface BindItem extends ListItem {
  source: string;
  bound?: boolean;
}

/**
 * 账号绑定 list
 * 添加账号绑定只需要在这里增加即可
 */
export const accountBindList: BindItem[] = [
  {
    avatar: <VbenIcon icon={'svg:dingding'} />,
    description: 'pages.core.oauth.bindDingTalk',
    source: SOCIAL_SOURCES.dingtalk,
    title: 'DingTalk',
  },
  {
    avatar: (
      <span
        class={cn('icon-[simple-icons--gitee]', 'size-6')}
        style={{ color: '#c71d23' }}
      />
    ),
    description: 'pages.core.oauth.bindGitee',
    source: SOCIAL_SOURCES.gitee,
    title: 'Gitee',
  },
  {
    avatar: (
      <span class={cn('icon-[fa--github-alt]', 'text-[#333]', 'size-6')} />
    ),
    description: 'pages.core.oauth.bindGithub',
    source: SOCIAL_SOURCES.github,
    title: 'Github',
  },
  {
    avatar: <VbenIcon icon={'svg:max-key'} />,
    description: 'pages.core.oauth.bindMaxkey',
    source: SOCIAL_SOURCES.maxkey,
    title: 'MaxKey',
  },
  {
    avatar: <VbenIcon icon={'svg:topiam'} />,
    description: 'pages.core.oauth.bindTopiam',
    source: SOCIAL_SOURCES.topiam,
    title: 'Topiam',
  },
  {
    avatar: <VbenIcon icon={'svg:feishu'} />,
    description: 'pages.core.oauth.bindFeishu',
    source: SOCIAL_SOURCES.feishu,
    title: 'Feishu',
  },
  {
    avatar: <VbenIcon icon={'svg:wecom'} />,
    description: 'pages.core.oauth.bindWeCom',
    source: SOCIAL_SOURCES.wecom,
    title: 'WeCom',
  },
  {
    avatar: <VbenIcon icon={'svg:wechat'} />,
    description: 'pages.core.oauth.bindWechat',
    source: SOCIAL_SOURCES.wechat,
    title: 'Wechat',
  },
];

export function useOAuthBinding() {
  const { globalLoading } = storeToRefs(useGlobalLoadingStore());
  async function handleAuthBinding(source: string) {
    try {
      globalLoading.value = true;
      // 这里返回打开授权页面的链接
      const href = await authBinding(source);
      window.location.href = href;
      // 不取消loading的原因在于href加载也会消耗时间  且跳出去会销毁
    } catch (e) {
      console.error(e);
      // 接口失败才需要关闭loading
      globalLoading.value = false;
    }
  }

  return {
    handleAuthBinding,
  };
}
