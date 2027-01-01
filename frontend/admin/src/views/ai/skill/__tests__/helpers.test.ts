import { describe, expect, it } from 'vitest';

import {
  diffLines,
  displayTime,
  filterSkills,
  formatBytes,
  fromMetadataForm,
  isEmptyMetadata,
  shortSha256,
  SKILL_METADATA_LIMITS,
  splitMetadataList,
  toMetadataForm,
  validateMetadataForm,
} from '../helpers';
import { filterSkillsFixture } from './skill-fixture';

describe('AI 技能辅助函数', () => {
  it('本地筛选按关键字、状态与创建时间半开区间过滤', () => {
    const rows = filterSkillsFixture();
    expect(
      filterSkills(rows, { keyword: '  REPORT ', status: '0' }).map(
        (row) => row.id,
      ),
    ).toEqual(['501']);
    expect(
      filterSkills(rows, {
        params: {
          beginTime: '2026-01-01T00:00:00.000Z',
          endTime: '2026-01-02T00:00:00.000Z',
        },
      }).map((row) => row.id),
    ).toEqual(['501']);
    expect(filterSkills(rows, { status: '-1' })).toHaveLength(rows.length);
    expect(filterSkills(rows, {})).toHaveLength(rows.length);
  });

  it('行级差异标出新增、删除与未变化行', () => {
    expect(diffLines('a\nb\nc', 'a\nc\nd')).toEqual([
      { text: 'a', type: 'same' },
      { text: 'b', type: 'remove' },
      { text: 'c', type: 'same' },
      { text: 'd', type: 'add' },
    ]);
  });

  it('元数据表单往返：中英文逗号拆分、空项清洗与空值回落', () => {
    expect(splitMetadataList(' 周报 ， 汇报,, ')).toEqual(['周报', '汇报']);

    const metadata = fromMetadataForm({
      boundTools: 'business:query_contract',
      intents: '合同审查',
      mcpServerIds: '',
      priority: 10,
      requiredPermissions: '',
      tags: '合同, 法务',
      variables: 'user_name',
      version: ' 1.2.0 ',
    });
    expect(metadata.version).toBe('1.2.0');
    expect(toMetadataForm(metadata).tags).toBe('合同, 法务');
    expect(toMetadataForm(null)).toMatchObject({ priority: 0, version: '' });
    expect(isEmptyMetadata(metadata)).toBe(false);
    expect(isEmptyMetadata(fromMetadataForm(toMetadataForm(undefined)))).toBe(
      true,
    );
  });

  it('元数据校验覆盖数量、长度、变量名与自述版本', () => {
    const base = {
      boundTools: '',
      intents: '',
      mcpServerIds: '',
      priority: 0,
      requiredPermissions: '',
      tags: '',
      variables: '',
      version: '',
    };

    expect(validateMetadataForm(base)).toEqual([]);

    expect(
      validateMetadataForm({
        ...base,
        tags: Array.from({ length: 11 }, (_, index) => `标签${index}`).join(
          ',',
        ),
      }),
    ).toContainEqual({ field: 'tags', key: 'listTooMany', max: 10 });

    expect(
      validateMetadataForm({
        ...base,
        boundTools: 'x'.repeat(SKILL_METADATA_LIMITS.toolKeyChars + 1),
      }),
    ).toContainEqual({
      field: 'boundTools',
      key: 'itemTooLong',
      max: SKILL_METADATA_LIMITS.toolKeyChars,
    });

    expect(
      validateMetadataForm({
        ...base,
        variables: 'good_name,1bad',
      }),
    ).toContainEqual({ key: 'variableInvalid', name: '1bad' });

    expect(
      validateMetadataForm({
        ...base,
        version: 'v'.repeat(SKILL_METADATA_LIMITS.versionChars + 1),
      }),
    ).toContainEqual({
      key: 'versionTooLong',
      max: SKILL_METADATA_LIMITS.versionChars,
    });
  });

  it('字节与摘要与时间展示口径统一', () => {
    expect(formatBytes(undefined)).toBe('-');
    expect(formatBytes(0)).toBe('0 B');
    expect(formatBytes(2048)).toBe('2.0 KB');
    expect(formatBytes(2 * 1024 * 1024)).toBe('2.0 MB');
    expect(shortSha256('0123456789abcdef')).toBe('01234567…');
    expect(shortSha256('')).toBe('-');
    expect(displayTime(null, '2026-01-01 10:00:00')).toBe(
      '2026-01-01 10:00:00',
    );
    expect(displayTime('2026-02-01 10:00:00', '2026-01-01')).toBe(
      '2026-02-01 10:00:00',
    );
  });
});
