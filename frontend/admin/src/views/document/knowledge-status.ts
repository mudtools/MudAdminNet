import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

/** 知识库导入状态统一取 ai_knowledge_doc_status 字典，未命中回退原始状态值 */
export function knowledgeStatusColor(status?: string) {
  return findDictOption(
    getDictOptions(DictEnum.AI_KNOWLEDGE_DOC_STATUS),
    status,
  )?.listClass;
}

export function knowledgeStatusLabel(status: string) {
  return dictLabel(getDictOptions(DictEnum.AI_KNOWLEDGE_DOC_STATUS), status);
}
