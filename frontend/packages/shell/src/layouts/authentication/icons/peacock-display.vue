<script setup lang="ts">
import { useI18n } from '@mud/ui/locales';

interface Props {
  /**
   * @zh_CN 无障碍标签
   */
  alt?: string;
}

const props = withDefaults(defineProps<Props>(), {
  alt: '',
});

const { t: $t } = useI18n();

const FEATHER_COUNT = 19;
const FEATHER_STEP = 8;
const FEATHER_PIVOT = '180 212';

const feathers = Array.from({ length: FEATHER_COUNT }, (_, index) => {
  const offset = index - (FEATHER_COUNT - 1) / 2;
  const angle = offset * FEATHER_STEP;
  return {
    angle,
    stagger: Math.abs(offset),
    transform: `rotate(${angle} ${FEATHER_PIVOT})`,
  };
});

const sparkles = [
  {
    transform: 'translate(35 89)',
    path: 'M0-6L1.6-1.6L6 0L1.6 1.6L0 6L-1.6 1.6L-6 0L-1.6-1.6Z',
    delay: '-0.4s',
  },
  {
    transform: 'translate(319 103)',
    path: 'M0-5L1.3-1.3L5 0L1.3 1.3L0 5L-1.3 1.3L-5 0L-1.3-1.3Z',
    delay: '-1.7s',
  },
  {
    transform: 'translate(53 174)',
    path: 'M0-4L1-1L4 0L1 1L0 4L-1 1L-4 0L-1-1Z',
    delay: '-2.3s',
  },
  {
    transform: 'translate(306 183)',
    path: 'M0-5L1.3-1.3L5 0L1.3 1.3L0 5L-1.3 1.3L-5 0L-1.3-1.3Z',
    delay: '-0.9s',
  },
];
</script>

<template>
  <div
    class="peacock-display"
    role="img"
    :aria-label="props.alt || $t('ui.widgets.illustration.peacock')"
  >
    <span class="peacock-display__halo" aria-hidden="true"></span>
    <svg
      aria-hidden="true"
      class="peacock-display__svg"
      focusable="false"
      viewBox="0 0 360 280"
    >
      <defs>
        <linearGradient id="biz-peacock-feather" x1="0" x2="0" y1="1" y2="0">
          <stop offset="0%" stop-color="var(--peacock-feather-start)" />
          <stop offset="52%" stop-color="var(--peacock-feather-middle)" />
          <stop offset="100%" stop-color="var(--peacock-feather-end)" />
        </linearGradient>
        <linearGradient id="biz-peacock-body" x1="0" x2="1" y1="0" y2="1">
          <stop offset="0%" stop-color="var(--peacock-body-start)" />
          <stop offset="100%" stop-color="var(--peacock-body-end)" />
        </linearGradient>
        <g id="biz-peacock-feather-shape">
          <path
            d="M180 212C177 190 176 166 178 142C179 124 178 108 180 92C181 76 188 58 180 22C172 58 179 76 180 92C182 108 181 124 182 142C184 166 183 190 180 212Z"
            fill="url(#biz-peacock-feather)"
            stroke="var(--peacock-feather-stroke)"
            stroke-width="1"
          />
          <path
            d="M180 210L180 91"
            fill="none"
            stroke="#fde68a"
            stroke-opacity=".55"
            stroke-linecap="round"
          />
          <g fill="none" stroke="#99f6e4" stroke-opacity=".45" stroke-width="1">
            <path d="M179 111L165 98M181 111L195 98" />
            <path d="M179 123L163 111M181 123L197 111" />
            <path d="M179 135L164 124M181 135L196 124" />
            <path d="M179 147L166 137M181 147L194 137" />
          </g>
          <ellipse cx="180" cy="72" rx="12" ry="17" fill="#fbbf24" />
          <ellipse cx="180" cy="72" rx="8.5" ry="12.5" fill="#14b8a6" />
          <ellipse cx="180" cy="73" rx="5" ry="8" fill="#1d4ed8" />
          <ellipse cx="180" cy="74" rx="2.5" ry="4.5" fill="#0f172a" />
          <ellipse cx="177.5" cy="68.5" rx="2" ry="3" fill="#fef3c7" />
        </g>
      </defs>

      <g class="peacock-display__sparkles">
        <g
          v-for="sparkle in sparkles"
          :key="sparkle.transform"
          :transform="sparkle.transform"
        >
          <path
            class="peacock-display__sparkle"
            :d="sparkle.path"
            :style="{ animationDelay: sparkle.delay }"
          />
        </g>
      </g>

      <g class="peacock-display__fan">
        <g
          v-for="feather in feathers"
          :key="feather.angle"
          :style="{
            '--peacock-angle': `${feather.angle}deg`,
            '--peacock-stagger': feather.stagger,
          }"
          :transform="feather.transform"
        >
          <g class="peacock-display__feather">
            <use href="#biz-peacock-feather-shape" />
          </g>
        </g>
      </g>

      <path
        class="peacock-display__tail"
        d="M167 191C151 199 143 218 150 231C159 244 202 244 211 231C218 218 209 199 193 191Z"
        fill="url(#biz-peacock-body)"
        stroke="var(--peacock-feather-stroke)"
        stroke-width="1.5"
      />
      <g fill="none" stroke="#5eead4" stroke-opacity=".5" stroke-width="1.2">
        <path d="M160 207Q151 220 158 231M173 203Q165 222 173 235" />
        <path d="M200 207Q209 220 202 231M187 203Q195 222 187 235" />
      </g>

      <g
        class="peacock-display__legs"
        fill="none"
        stroke="#d97706"
        stroke-linecap="round"
        stroke-linejoin="round"
        stroke-width="3"
      >
        <path d="M174 219L170 238L160 241M170 238L169 242M170 238L177 242" />
        <path d="M187 219L192 238L202 241M192 238L191 242M192 238L185 242" />
      </g>

      <ellipse
        class="peacock-display__shadow"
        cx="181"
        cy="246"
        rx="55"
        ry="6"
        fill="var(--peacock-shadow)"
      />

      <g class="peacock-display__bird">
        <path
          d="M180 190C169 177 167 160 173 145C178 132 176 124 173 120"
          fill="none"
          stroke="url(#biz-peacock-body)"
          stroke-linecap="round"
          stroke-width="15"
        />
        <ellipse
          cx="180"
          cy="201"
          rx="24"
          ry="31"
          fill="url(#biz-peacock-body)"
          stroke="var(--peacock-feather-stroke)"
          stroke-width="1.5"
          transform="rotate(-6 180 201)"
        />
        <path
          class="peacock-display__wing"
          d="M174 187C162 197 166 216 180 222C192 216 195 198 184 187C181 195 178 199 174 187Z"
          fill="var(--peacock-wing)"
          stroke="#99f6e4"
          stroke-opacity=".45"
        />
        <path
          d="M174 203Q180 207 186 202M175 210Q181 214 187 209"
          fill="none"
          stroke="#99f6e4"
          stroke-linecap="round"
          stroke-opacity=".6"
        />

        <g class="peacock-display__head">
          <g
            class="peacock-display__crest"
            fill="none"
            stroke="#0f766e"
            stroke-linecap="round"
            stroke-width="2"
          >
            <path
              d="M172 109Q168 98 165 89M177 107Q178 94 179 85M182 109Q187 99 192 92"
            />
            <g fill="#fbbf24" stroke="none">
              <ellipse cx="165" cy="88" rx="3" ry="4" />
              <ellipse cx="179" cy="84" rx="3" ry="4" />
              <ellipse cx="192" cy="91" rx="3" ry="4" />
            </g>
          </g>
          <ellipse
            cx="174"
            cy="118"
            rx="13"
            ry="12"
            fill="url(#biz-peacock-body)"
            stroke="var(--peacock-feather-stroke)"
            stroke-width="1.2"
          />
          <g class="peacock-display__eye">
            <path
              d="M165 115Q172 108 181 112L187 118Q179 127 169 123Z"
              fill="#f8fafc"
              opacity=".92"
            />
            <circle cx="178.5" cy="117.5" r="3.2" fill="#0f172a" />
            <circle cx="179.5" cy="116.5" r="1" fill="#fff" />
          </g>
          <path d="M184 119L207 124L184 129Z" fill="#f59e0b" />
          <path d="M187 124L204 124" stroke="#d97706" stroke-linecap="round" />
        </g>
      </g>

      <line
        class="peacock-display__ground"
        x1="72"
        x2="288"
        y1="248"
        y2="248"
      />
    </svg>
  </div>
</template>

<style scoped>
.peacock-display {
  --peacock-body-end: #06b6d4;
  --peacock-body-start: #0f766e;
  --peacock-feather-end: #2563eb;
  --peacock-feather-middle: #14b8a6;
  --peacock-feather-start: #047857;
  --peacock-feather-stroke: rgb(6 78 59 / 24%);
  --peacock-ground: #cbd5e1;
  --peacock-halo: #2dd4bf;
  --peacock-shadow: #0f172a;
  --peacock-wing: #0d9488;

  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: clamp(280px, 25vw, 440px);
  aspect-ratio: 9 / 7;
}

/* 光晕独立成层：只走 transform / opacity 合成，不触发大面积 SVG 重绘 */
.peacock-display__halo {
  position: absolute;
  inset: 5.4% 4.4%;
  pointer-events: none;
  background: radial-gradient(closest-side, var(--peacock-halo), transparent);
  border-radius: 50%;
  opacity: 0.3;
  animation: peacock-halo 7s ease-in-out infinite;
  will-change: opacity, transform;
}

.peacock-display__svg {
  position: relative;
  display: block;
  width: 100%;
  height: 100%;
  overflow: visible;
}

/* 每根羽毛各自收拢 / 展开，--peacock-stagger 让外侧羽毛滞后形成由内向外的涟漪 */
.peacock-display__feather {
  transform-origin: 180px 212px;
  transform-box: view-box;
  animation: peacock-feather 8s infinite backwards;
  animation-delay: calc(var(--peacock-stagger, 0) * 0.035s);
}

.peacock-display__tail {
  transform-origin: 180px 198px;
  transform-box: view-box;
  animation: peacock-tail-sway 3.5s ease-in-out infinite;
}

.peacock-display__legs {
  opacity: 0.9;
}

.peacock-display__shadow {
  opacity: 0.14;
  transform-origin: center;
  transform-box: fill-box;
  animation: peacock-shadow 3.5s ease-in-out infinite;
}

.peacock-display__bird {
  filter: drop-shadow(0 2px 3px rgb(15 23 42 / 12%));
  transform-origin: 180px 205px;
  transform-box: view-box;
  animation: peacock-bob 3.5s ease-in-out infinite;
}

.peacock-display__wing {
  transform-origin: 180px 199px;
  transform-box: view-box;
  animation: peacock-wing 3.5s ease-in-out infinite;
}

.peacock-display__head {
  transform-origin: 176px 129px;
  transform-box: view-box;
  animation: peacock-head 5.6s ease-in-out infinite;
}

.peacock-display__crest {
  transform-origin: 177px 109px;
  transform-box: view-box;
  animation: peacock-crest 3.5s ease-in-out infinite;
}

.peacock-display__eye {
  transform-origin: 178.5px 117.5px;
  transform-box: view-box;
  animation: peacock-blink 6s linear infinite;
}

.peacock-display__ground {
  stroke: var(--peacock-ground);
  stroke-width: 2;
  stroke-linecap: round;
}

.peacock-display__sparkle {
  opacity: 0.65;
  fill: #fbbf24;
  transform-origin: center;
  transform-box: fill-box;
  animation: peacock-sparkle 3.2s ease-in-out infinite;
}

:global(.dark .peacock-display) {
  --peacock-body-end: #22d3ee;
  --peacock-body-start: #0f766e;
  --peacock-feather-end: #60a5fa;
  --peacock-feather-middle: #2dd4bf;
  --peacock-feather-start: #059669;
  --peacock-feather-stroke: rgb(94 234 212 / 28%);
  --peacock-ground: #334155;
  --peacock-halo: #14b8a6;
  --peacock-shadow: #020617;
  --peacock-wing: #0891b2;
}

@media (prefers-reduced-motion: reduce) {
  .peacock-display * {
    animation: none !important;
  }
}

@keyframes peacock-halo {
  0%,
  100% {
    opacity: 0.2;
    transform: scale(0.96);
  }

  50% {
    opacity: 0.34;
    transform: scale(1.04);
  }
}

@keyframes peacock-feather {
  0%,
  5%,
  95%,
  100% {
    transform: rotate(calc(var(--peacock-angle, 0deg) * -0.95)) scale(0.5);
    animation-timing-function: cubic-bezier(0.3, 1.25, 0.45, 1);
  }

  15% {
    transform: rotate(0deg) scale(1);
  }

  34% {
    transform: rotate(calc(var(--peacock-angle, 0deg) * 0.04)) scale(1.02);
  }

  52% {
    transform: rotate(0deg) scale(1);
  }

  70% {
    transform: rotate(calc(var(--peacock-angle, 0deg) * 0.04)) scale(1.02);
  }

  84% {
    transform: rotate(0deg) scale(1);
    animation-timing-function: cubic-bezier(0.5, 0, 0.8, 0.3);
  }
}

@keyframes peacock-tail-sway {
  0%,
  100% {
    transform: rotate(-1deg);
  }

  50% {
    transform: rotate(1.5deg);
  }
}

@keyframes peacock-shadow {
  0%,
  100% {
    opacity: 0.14;
    transform: scaleX(1);
  }

  50% {
    opacity: 0.1;
    transform: scaleX(0.92);
  }
}

@keyframes peacock-bob {
  0%,
  100% {
    transform: translateY(0);
  }

  50% {
    transform: translateY(-2px);
  }
}

@keyframes peacock-wing {
  0%,
  100% {
    transform: rotate(0deg);
  }

  50% {
    transform: rotate(-2deg);
  }
}

@keyframes peacock-head {
  0%,
  100% {
    transform: rotate(-1.5deg);
  }

  35% {
    transform: rotate(2deg);
  }

  70% {
    transform: rotate(-0.5deg);
  }
}

@keyframes peacock-crest {
  0%,
  100% {
    transform: rotate(-2deg);
  }

  50% {
    transform: rotate(2.5deg);
  }
}

@keyframes peacock-blink {
  0%,
  43%,
  47%,
  100% {
    transform: scaleY(1);
  }

  45% {
    transform: scaleY(0.1);
  }
}

@keyframes peacock-sparkle {
  0%,
  100% {
    opacity: 0;
    transform: rotate(0deg) scale(0.4);
  }

  45% {
    opacity: 0.9;
    transform: rotate(45deg) scale(1);
  }

  70% {
    opacity: 0;
    transform: rotate(90deg) scale(1.2);
  }
}
</style>
