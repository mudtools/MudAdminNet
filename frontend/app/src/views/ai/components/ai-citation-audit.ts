import type { AiChatBubble } from '@mud/core/ai';

import { $t as t } from '@/locales';

export interface AiCitationAuditBadge {
  label: string;
  title: string;
  warn: boolean;
}

/**
 * 引用审计可信度角标（与 SSE citations 帧同口径）：
 * strict 服务端已剔除未核实引用；warn 存在待核实项，需弱化提示。
 */
export function citationAuditOf(
  bubble: AiChatBubble,
): AiCitationAuditBadge | null {
  const audit = bubble.citationAudit;
  if (!audit || audit.total <= 0) {
    return null;
  }
  const warn = audit.mode !== 'strict' && audit.unverified > 0;
  return {
    label: t(
      warn
        ? 'pages.app.ai.message.citationAuditWarn'
        : 'pages.app.ai.message.citationAuditStrict',
      {
        total: audit.total,
        verified: audit.verified,
        unverified: audit.unverified,
      },
    ),
    title: t(
      warn
        ? 'pages.app.ai.message.citationAuditWarnTitle'
        : 'pages.app.ai.message.citationAuditStrictTitle',
    ),
    warn,
  };
}
