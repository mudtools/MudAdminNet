import type { AiAgent, AiAgentPublishIssue } from '@/api/ai/agent/model';

import { h } from 'vue';

import {
  aiAgentPublish,
  aiAgentPublishCheck,
  aiAgentVersionInfo,
} from '@/api/ai/agent';

type Translate = (key: string, params?: Record<string, unknown>) => string;

interface PublishActionDeps {
  refresh: () => Promise<void> | void;
  router: { push: (target: string) => unknown };
  t: Translate;
}

/** 技能依赖工具未授权：除提示文案外给出工具授权页入口，避免用户找不到修复路径 */
function warningNode(
  item: AiAgentPublishIssue,
  t: Translate,
  router: PublishActionDeps['router'],
) {
  if (item.code !== 'skill_tool_not_granted') {
    return h('div', `· ${item.message}`);
  }
  return h('div', { class: 'flex flex-col gap-1' }, [
    h('div', `· ${item.message}`),
    h(
      'a',
      {
        class: 'text-primary cursor-pointer hover:underline',
        href: '/ai/tool',
        onClick: (event: MouseEvent) => {
          event.preventDefault();
          void router.push('/ai/tool');
        },
      },
      t('pages.ai.agent.publishGrantTool'),
    ),
  ]);
}

/** 发布智能体：先取草稿乐观锁版本并做体检，Warning 需用户确认后继续 */
export async function publishAgent(
  row: AiAgent,
  deps: PublishActionDeps,
): Promise<void> {
  const { refresh, router, t } = deps;
  const draftVersionId = row.draftVersionId;
  if (!draftVersionId) {
    window.message.warning(t('pages.ai.agent.notPublishableDraft'));
    return;
  }
  const draft = await aiAgentVersionInfo(draftVersionId);
  const draftVersion = draft?.version;
  if (!draftVersion) {
    window.message.warning(t('pages.ai.agent.draftVersionMissing'));
    return;
  }
  const check = await aiAgentPublishCheck(row.id, draftVersionId);
  const blocking = check.issues.filter((item) => item.level === 'blocking');
  if (blocking.length > 0) {
    window.modal.error({
      content: h(
        'div',
        blocking.map((item) => h('div', item.message)),
      ),
      okText: t('pages.ai.agent.gotIt'),
      title: t('pages.ai.agent.publishCheckFailedTitle'),
    });
    return;
  }
  const warnings = check.issues.filter((item) => item.level === 'warning');
  window.modal.confirm({
    content:
      warnings.length > 0
        ? h('div', { class: 'flex flex-col gap-2' }, [
            h('div', t('pages.ai.agent.publishWarningsTip')),
            ...warnings.map((item) => warningNode(item, t, router)),
          ])
        : t('pages.ai.agent.publishConfirm', { name: row.name }),
    okText: t('pages.ai.agent.publish'),
    title: t('pages.ai.agent.publishTitle'),
    onOk: async () => {
      await aiAgentPublish(row.id, {
        agentVersionId: draftVersionId,
        version: draftVersion,
      });
      await refresh();
    },
  });
}
