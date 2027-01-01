import type { AiToolRoleGrantItem } from '@/api/ai/tool/model';

type LabelTranslate = (key: string, params?: Record<string, unknown>) => string;

const CATEGORY_LABEL_KEYS: Record<string, string> = {
  builtin: 'pages.ai.tool.category.builtin',
  business: 'pages.ai.tool.category.business',
  mcp: 'pages.ai.tool.category.mcp',
  skill: 'pages.ai.tool.category.skill',
  retrieval: 'pages.ai.tool.category.retrieval',
  agent: 'pages.ai.tool.category.agent',
  information: 'pages.ai.tool.category.information',
  sandbox: 'pages.ai.tool.category.sandbox',
};

const EFFECT_LABEL_KEYS: Record<string, string> = {
  read: 'pages.ai.tool.effect.read',
  proposal: 'pages.ai.tool.effect.proposal',
  code: 'pages.ai.tool.effect.code',
  network: 'pages.ai.tool.effect.network',
  external: 'pages.ai.tool.effect.external',
};

export function categoryLabel(t: LabelTranslate, code?: null | string) {
  if (!code) {
    return '';
  }
  const key = CATEGORY_LABEL_KEYS[code];
  return key ? t(key) : code;
}

export function effectLabel(t: LabelTranslate, kind?: null | string) {
  if (!kind) {
    return '';
  }
  const key = EFFECT_LABEL_KEYS[kind];
  return key ? t(key) : '';
}

/** 角色授权标签：生效角色显示角色名，失效授权标注停用或已删除 */
export function roleGrantLabel(t: LabelTranslate, grant: AiToolRoleGrantItem) {
  const name = grant.roleName || `#${grant.roleId}`;
  if (grant.state === 'enabled') {
    return name;
  }
  if (grant.state === 'disabled') {
    return `${name} · ${t('pages.ai.tool.drawer.invalidDisabled')}`;
  }
  return grant.roleName
    ? t('pages.ai.tool.drawer.invalidDeletedNamed', { name: grant.roleName })
    : t('pages.ai.tool.drawer.invalidDeleted', { id: String(grant.roleId) });
}
