import type { AiSkill } from '@/api/ai/skill/model';

export const enabledSkill: AiSkill = {
  activeReferenceCount: 1,
  createTime: '2026-01-01T09:00:00Z',
  description: '生成周报的技能',
  id: '501',
  latestVersionId: '702',
  latestVersionNo: 2,
  name: 'report-helper',
  remark: null,
  resourceCount: 2,
  sha256: 'abcdef0123456789abcdef',
  sizeBytes: 2048,
  status: '0',
  updateTime: '2026-02-01 09:00:00',
  versionCount: 2,
};

export const disabledSkill: AiSkill = {
  activeReferenceCount: 0,
  createTime: '2026-01-02T09:00:00Z',
  description: '旧的技能',
  id: '502',
  latestVersionId: '703',
  latestVersionNo: 1,
  name: 'old-helper',
  remark: null,
  resourceCount: 1,
  sha256: '1111111122222222',
  sizeBytes: 1024,
  status: '1',
  updateTime: '2026-01-02 09:00:00',
  versionCount: 1,
};

export function filterSkillsFixture(): AiSkill[] {
  return [enabledSkill, disabledSkill];
}
