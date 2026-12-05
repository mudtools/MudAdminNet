<script setup lang="ts">
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';

import gen1 from './gen-1.png';
import gen2 from './gen-2.png';

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const [Modal] = useVbenModal({
  title: t('pages.tool.gen.howToUseTitle'),
  fullscreenButton: false,
  footer: false,
});
</script>

<template>
  <Modal :width="700">
    <div class="p-4">
      <div class="mb-4 text-lg font-bold text-red-500">
        {{ $t('pages.tool.gen.howToUseIntro') }}
      </div>
      <div class="mb-4 text-lg font-bold text-blue-500">
        {{ $t('pages.tool.gen.howToUseScriptPath') }}
      </div>
      <div class="flex flex-wrap items-center">
        <div>
          <div class="mb-4 text-lg font-bold">
            {{ $t('pages.tool.gen.howToUseStep1') }}
          </div>
          <img
            :src="gen1"
            :alt="$t('pages.tool.gen.exampleImage')"
            class="mb-4 h-72"
          />
        </div>
        <div class="pl-5">
          <div class="mb-4 text-lg font-bold">
            {{ $t('pages.tool.gen.howToUseStep2') }}
          </div>
          <img
            :src="gen2"
            :alt="$t('pages.tool.gen.exampleImage')"
            class="mb-4 h-72"
          />
        </div>
      </div>
      <div class="mb-4 text-lg font-bold">
        {{ $t('pages.tool.gen.howToUseStep3') }}
      </div>
      <div class="mb-4 text-lg font-bold">
        {{ $t('pages.tool.gen.howToUseStep4') }}
      </div>
    </div>
  </Modal>
</template>
