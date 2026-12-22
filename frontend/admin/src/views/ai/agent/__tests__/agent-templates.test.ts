import type { AgentDraftForm } from '../composables/agent-draft-context';

import { describe, expect, it } from 'vitest';

import {
  agentTemplates,
  applyAgentTemplate,
  findAgentTemplate,
} from '../agent-templates';
import { getDefaultValues } from '../composables/agent-draft-config';

function createForm(): AgentDraftForm {
  return { ...getDefaultValues(), knowledgeIds: ['1'], mcpServerIds: ['m'] };
}

describe('预置智能体模板（前端资产）', () => {
  it('提供 §8.5 的四套模板且模式/深度/工具符合口径', () => {
    const ids = agentTemplates.map((item) => item.id);
    expect(ids).toEqual([
      'knowledge-qa',
      'deep-research',
      'structured-extract',
      'customer-service',
    ]);

    const byId = Object.fromEntries(
      agentTemplates.map((item) => [item.id, item]),
    );
    expect(byId['knowledge-qa']).toMatchObject({
      agenticDepth: 'medium',
      retrievalMode: 'agentic',
      toolNames: ['search_knowledge', 'read_chunk'],
    });
    expect(byId['deep-research']).toMatchObject({
      agenticDepth: 'high',
      retrievalMode: 'agentic',
    });
    expect(byId['deep-research']?.toolNames).toHaveLength(4);
    expect(byId['structured-extract']).toMatchObject({
      agenticDepth: 'low',
      retrievalMode: 'prefetch',
      toolNames: ['read_chunk'],
    });
    expect(byId['customer-service']).toMatchObject({
      agenticDepth: 'low',
      retrievalMode: 'agentic',
    });
  });

  it('按 id 查找模板，未知 id 返回 undefined', () => {
    expect(findAgentTemplate('deep-research')?.id).toBe('deep-research');
    expect(findAgentTemplate('missing')).toBeUndefined();
    expect(findAgentTemplate(undefined)).toBeUndefined();
  });

  it('套用模板写回完整草稿配置并清空提示词版本钉住', () => {
    const form = createForm();
    const template = findAgentTemplate('deep-research');
    if (!template) {
      throw new Error('缺少 deep-research 模板');
    }
    const t = (key: string) => `t:${key}`;

    applyAgentTemplate(form, template, t);

    expect(form.name).toBe(`t:${template.nameKey}`);
    expect(form.description).toBe(`t:${template.sceneKey}`);
    expect(form.retrievalMode).toBe('agentic');
    expect(form.agenticDepth).toBe('high');
    expect(form.toolNames).toEqual([...template.toolNames]);
    expect(form.temperature).toBe(0.4);
    expect(form.maxOutputTokens).toBe(8192);
    expect(form.promptKey).toBe('deep.research');
    expect(form.promptVersion).toBeNull();
  });

  it('套用模板不触碰资产字段与关系字段', () => {
    const form = createForm();
    const template = findAgentTemplate('knowledge-qa');
    if (!template) {
      throw new Error('缺少 knowledge-qa 模板');
    }

    applyAgentTemplate(form, template, (key) => key);

    expect(form.agentKey).toBe('');
    expect(form.knowledgeIds).toEqual(['1']);
    expect(form.mcpServerIds).toEqual(['m']);
  });
});
