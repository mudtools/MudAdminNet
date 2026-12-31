import type { RouteRecordRaw } from 'vue-router';

/**
 * AI 知识库文档工作台：隐藏路由，不占侧栏。
 *
 * 由知识库列表页「文档」按钮以 `/ai-knowledge/workspace?knowledgeId=xx` 打开，
 * tab key 取自 `fullPath`，因此**不同库 = 不同标签页**；
 * 页内 Tab、筛选、页码一律留在组件内部状态，禁止写进 URL（否则 tab 爆炸）。
 */
const routes: RouteRecordRaw[] = [
  {
    component: () => import('@/views/ai-knowledge/workspace/index.vue'),
    meta: {
      // 侧栏保持高亮「知识库」（use-layout-menu 读取 activePath）
      activePath: '/ai-knowledge/library',
      hideInMenu: true,
      icon: 'lucide:book-open-text',
      // 刻意不缓存：切回标签页时重新取数，避免缓存与实时状态不一致
      keepAlive: false,
      title: 'pages.ai.knowledge.workspaceTitle',
    },
    name: 'AiKnowledgeWorkspace',
    path: '/ai-knowledge/workspace',
  },
];

export default routes;
