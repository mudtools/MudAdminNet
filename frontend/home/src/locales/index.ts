import type {
  LocaleSetupOptions,
  SupportedLanguagesType,
} from '@mud/ui/locales';

import type { App } from 'vue';

import { BIZ_APP_NAME } from '@mud/core/branding';
import { createLocaleRuntime, getLocaleMessages } from '@mud/ui/locales';

const bizMessages = {
  biz: {
    appName: BIZ_APP_NAME,
    login: {
      title: `登录${BIZ_APP_NAME}`,
      subtitle: '使用企业账号继续',
      username: '请输入用户名',
      password: '请输入密码',
      captcha: '请输入验证码',
      remember: '记住账号',
      submit: '登录',
      entryLoading: '正在读取入口配置',
      exchangeFailed: '入口票据无效或已过期，请重新登录',
      configFailed: '无法读取入口配置，请确认服务端已升级',
    },
    common: {
      loading: '加载中',
      empty: '暂无数据',
      retry: '重试',
      viewAll: '查看全部',
      logout: '退出登录',
      profile: '个人中心',
      backHome: '返回工作台',
      unavailable: '功能暂不可用',
    },
    dashboard: {
      title: '工作台',
      greeting: '您好，{name}',
      apps: '我的应用',
      tasks: '待办摘要',
      messages: '未读消息',
      notices: '最新公告',
      noApps: '暂无可见应用',
      appUnavailable: '应用暂无可用菜单',
      taskName: '流程',
      applicant: '申请人',
      created: '发起时间',
    },
    message: {
      title: '消息中心',
      type: '消息类型',
      all: '全部',
      system: '系统消息',
      notice: '通知公告',
      workflow: '工作流消息',
      unreadOnly: '仅看未读',
      markRead: '标记已读',
      markAllRead: '全部已读',
      invalidLink: '消息不存在、已失效或无权访问',
      content: '消息内容',
      source: '来源',
      read: '已读',
      unread: '未读',
    },
    notice: {
      title: '公告',
      publishedBy: '发布人',
      publishedAt: '发布时间',
    },
    profile: {
      title: '个人中心',
      basic: '基本信息',
      channels: '渠道绑定状态',
      nickName: '昵称',
      email: '邮箱',
      phone: '手机号码',
      gender: '性别',
      male: '男',
      female: '女',
      unknown: '未知',
      dept: '部门',
      roles: '角色',
      posts: '岗位',
      lastLogin: '最近登录',
      save: '保存资料',
      saveSuccess: '个人资料已更新',
      bound: '已绑定',
      unbound: '未绑定',
      unbind: '解除绑定',
      unbindSuccess: '渠道绑定已解除',
      channelUnknown: '其他渠道',
    },
    workflow: {
      wait: '我的待办',
      finish: '我的已办',
      copy: '我的抄送',
      start: '发起申请',
      current: '我的申请',
      detail: '流程详情',
      resolving: '正在解析共享流程视图',
      unavailable: '共享流程视图尚未接入',
      unavailableDesc:
        '当前 @mud/workflow/views 未导出对应业务视图。请合并共享导出后重试，本页不会复制流程实现。',
    },
    entry: {
      title: '入口切换',
      current: '当前入口',
      switching: '正在切换',
      forbidden: '无权访问目标入口',
      failed: '入口切换失败，请稍后重试',
    },
    fallback: {
      forbidden: '无权访问此页面',
      notFound: '页面不存在或已下线',
    },
  },
  'ui.fallback.http.unauthorized': '登录状态已失效，请重新登录',
  'http.operationSuccess': '操作成功',
  'http.apiRequestFailed': '请求失败，请稍后重试',
} as const;

export const localeRuntime = createLocaleRuntime();

export const { $t, antdLocale, i18n } = localeRuntime;

async function loadMessages(lang: SupportedLanguagesType) {
  const shared = await getLocaleMessages(lang);
  return {
    ...(shared?.default ?? {}),
    ...(lang === 'zh-CN' ? bizMessages : {}),
  } as Record<string, string>;
}

export function setupI18n(app: App, options: LocaleSetupOptions = {}) {
  return localeRuntime.setupI18n(app, {
    ...options,
    loadMessages,
  });
}

export { I18nT, useI18n } from '@mud/ui/locales';
