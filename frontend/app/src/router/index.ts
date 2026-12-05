import type { RouteRecordRaw } from 'vue-router';

import { createRouter, createWebHashHistory } from 'vue-router';

declare module 'vue-router' {
  interface RouteMeta {
    /** 隐藏底部导航：二级页面与带底部操作栏的页面都只留返回按钮，Tabbar 只出现在四个根页签 */
    hideTabbar?: boolean;
    /** 菜单驱动页面所需的后端权限码；守卫据此拦截越权直达 */
    permission?: string;
    /** 公开页：无需会话即可访问 */
    public?: boolean;
    title?: string;
  }
}

const routes: RouteRecordRaw[] = [
  {
    path: '/login',
    name: 'login',
    component: () => import('@/views/auth/LoginView.vue'),
    meta: { title: '登录', public: true },
  },
  {
    path: '/session-expired',
    name: 'session-expired',
    component: () => import('@/views/errors/SessionExpiredView.vue'),
    meta: { title: '会话已过期', public: true },
  },
  {
    path: '/403',
    name: 'forbidden',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: '403' },
    meta: { title: '无访问权限', public: true },
  },
  {
    path: '/offline',
    name: 'offline',
    component: () => import('@/views/errors/OfflineView.vue'),
    meta: { title: '网络已断开', public: true },
  },
  {
    path: '/error',
    name: 'app-error',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: 'error' },
    meta: { title: '页面加载失败', public: true },
  },
  {
    path: '/',
    component: () => import('@/layouts/MobileLayout.vue'),
    children: [
      {
        path: '',
        name: 'home',
        component: () => import('@/views/dashboard/HomeView.vue'),
        meta: { title: '工作台' },
      },
      {
        // 发起流程：菜单驱动，权限码对齐后端 workflow/start/index 菜单
        path: 'start',
        name: 'start',
        component: () => import('@/views/start/StartListView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'workflow:task:start',
          title: '发起流程',
        },
      },
      {
        // 在线表单发起：端内通用渲染页，按 definitionId 动态装载表单规则
        path: 'start-form/:definitionId',
        name: 'start-form',
        component: () => import('@/views/start/StartFormView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'workflow:task:start',
          title: '填写表单',
        },
      },
      {
        path: 'tasks/:kind(wait|copy|done)',
        name: 'tasks',
        component: () => import('@/views/tasks/TaskListView.vue'),
        meta: { title: '任务' },
      },
      {
        path: 'tasks/:kind(wait|copy|done)/:taskId',
        name: 'task-detail',
        component: () => import('@/views/tasks/TaskDetailView.vue'),
        meta: { hideTabbar: true, title: '任务详情' },
      },
      {
        // 文档中心：静态页面（组件复用 @mud/documents），入口由后端 mobile 菜单驱动
        path: 'documents',
        name: 'documents',
        component: () => import('@/views/documents/DocumentListView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:list',
          title: '文档',
        },
      },
      {
        path: 'documents/recycle',
        name: 'documents-recycle',
        component: () => import('@/views/documents/DocumentRecycleView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:recycle:list',
          title: '我的回收站',
        },
      },
      {
        path: 'documents/:id',
        name: 'document-detail',
        component: () => import('@/views/documents/DocumentDetailView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:list',
          title: '文档详情',
        },
      },
      {
        path: 'ai',
        name: 'ai',
        component: () => import('@/views/ai/AiChatView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'ai:chat:use',
          title: 'AI 对话',
        },
      },
      {
        // AI 知识库：只读浏览，入口由后端 mobile 菜单驱动
        path: 'knowledge',
        name: 'knowledge',
        component: () => import('@/views/ai/KnowledgeView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'ai:knowledge:apply',
          title: 'AI 知识库',
        },
      },
      {
        path: 'messages',
        name: 'messages',
        component: () => import('@/views/messages/MessagesView.vue'),
        meta: { title: '消息' },
      },
      {
        path: 'profile',
        name: 'profile',
        component: () => import('@/views/profile/ProfileView.vue'),
        meta: { title: '我的' },
      },
      {
        path: 'devices',
        name: 'devices',
        component: () => import('@/views/devices/DevicesView.vue'),
        meta: { hideTabbar: true, title: '登录设备' },
      },
    ],
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: '404' },
    meta: { title: '页面不存在', public: true },
  },
];

export const router = createRouter({
  history: createWebHashHistory(),
  routes,
  scrollBehavior: (_to, _from, saved) => saved ?? { top: 0 },
});

export type AppRouter = typeof router;
