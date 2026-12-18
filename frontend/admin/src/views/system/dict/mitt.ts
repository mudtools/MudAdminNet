import { mitt } from '@/utils';

/**
 * dictType: string
 */
type Events = {
  dataChanged: void;
  reset: void;
  rowClick: string;
};

export const emitter = mitt<Events>();
