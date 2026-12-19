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
    meta: { title: 'pages.app.router.login', public: true },
  },
  {
    path: '/session-expired',
    name: 'session-expired',
    component: () => import('@/views/errors/SessionExpiredView.vue'),
    meta: { title: 'pages.app.router.sessionExpired', public: true },
  },
  {
    path: '/403',
    name: 'forbidden',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: '403' },
    meta: { title: 'pages.app.router.forbidden', public: true },
  },
  {
    path: '/offline',
    name: 'offline',
    component: () => import('@/views/errors/OfflineView.vue'),
    meta: { title: 'pages.app.router.offline', public: true },
  },
  {
    path: '/error',
    name: 'app-error',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: 'error' },
    meta: { title: 'pages.app.router.appError', public: true },
  },
  {
    path: '/',
    component: () => import('@/layouts/MobileLayout.vue'),
    children: [
      {
        path: '',
        name: 'home',
        component: () => import('@/views/dashboard/HomeView.vue'),
        meta: { title: 'pages.app.router.home' },
      },
      {
        // 发起流程：菜单驱动，权限码对齐后端 workflow/start/index 菜单
        path: 'start',
        name: 'start',
        component: () => import('@/views/start/StartListView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'workflow:task:start',
          title: 'pages.app.router.start',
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
          title: 'pages.app.router.startForm',
        },
      },
      {
        path: 'tasks/:kind(wait|copy|done)',
        name: 'tasks',
        component: () => import('@/views/tasks/TaskListView.vue'),
        meta: { title: 'pages.app.router.tasks' },
      },
      {
        path: 'tasks/:kind(wait|copy|done)/:taskId',
        name: 'task-detail',
        component: () => import('@/views/tasks/TaskDetailView.vue'),
        meta: { hideTabbar: true, title: 'pages.app.router.taskDetail' },
      },
      {
        // 文档中心：静态页面（组件复用 @mud/documents），入口由后端 mobile 菜单驱动
        path: 'documents',
        name: 'documents',
        component: () => import('@/views/documents/DocumentListView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:list',
          title: 'pages.app.router.documents',
        },
      },
      {
        path: 'documents/recycle',
        name: 'documents-recycle',
        component: () => import('@/views/documents/DocumentRecycleView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:recycle:list',
          title: 'pages.app.router.documentsRecycle',
        },
      },
      {
        path: 'documents/:id',
        name: 'document-detail',
        component: () => import('@/views/documents/DocumentDetailView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'document:list',
          title: 'pages.app.router.documentDetail',
        },
      },
      {
        path: 'ai',
        name: 'ai',
        component: () => import('@/views/ai/AiChatView.vue'),
        meta: {
          hideTabbar: true,
          permission: 'ai:chat:use',
          title: 'pages.app.router.ai',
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
          title: 'pages.app.router.knowledge',
        },
      },
      {
        path: 'messages',
        name: 'messages',
        component: () => import('@/views/messages/MessagesView.vue'),
        meta: { title: 'pages.app.router.messages' },
      },
      {
        path: 'profile',
        name: 'profile',
        component: () => import('@/views/profile/ProfileView.vue'),
        meta: { title: 'pages.app.router.profile' },
      },
      {
        path: 'devices',
        name: 'devices',
        component: () => import('@/views/devices/DevicesView.vue'),
        meta: { hideTabbar: true, title: 'pages.app.router.devices' },
      },
    ],
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/errors/ErrorView.vue'),
    props: { code: '404' },
    meta: { title: 'pages.app.router.notFound', public: true },
  },
];

export const router = createRouter({
  history: createWebHashHistory(),
  routes,
  scrollBehavior: (_to, _from, saved) => saved ?? { top: 0 },
});

export type AppRouter = typeof router;
