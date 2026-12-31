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
</script>

<template>
  <div
    class="pelican-bike"
    role="img"
    :aria-label="props.alt || $t('ui.widgets.illustration.pelican')"
  >
    <svg
      aria-hidden="true"
      class="pelican-bike__svg"
      focusable="false"
      viewBox="0 0 320 200"
    >
      <!-- 地面 -->
      <ellipse class="pb-shadow" cx="164" cy="172" rx="92" ry="5" />
      <line class="pb-ground" x1="10" x2="310" y1="170" y2="170" />
      <line class="pb-road" x1="10" x2="310" y1="170" y2="170" />

      <!-- 速度线 -->
      <g class="pb-streaks">
        <line
          class="pb-streak pb-streak--1"
          x1="286"
          x2="312"
          y1="62"
          y2="62"
        />
        <line
          class="pb-streak pb-streak--2"
          x1="278"
          x2="304"
          y1="44"
          y2="44"
        />
        <line
          class="pb-streak pb-streak--3"
          x1="290"
          x2="312"
          y1="80"
          y2="80"
        />
      </g>

      <!-- 后轮 -->
      <g class="pb-wheel pb-wheel--rear">
        <circle class="pb-wheel__tire" cx="96" cy="136" r="34" />
        <circle class="pb-wheel__rim" cx="96" cy="136" r="27" />
        <g class="pb-wheel__spokes">
          <line x1="96" x2="96" y1="110" y2="162" />
          <line x1="70" x2="122" y1="136" y2="136" />
          <line x1="78" x2="114" y1="118" y2="154" />
          <line x1="114" x2="78" y1="118" y2="154" />
          <circle class="pb-wheel__reflector" cx="96" cy="115" r="2.5" />
        </g>
      </g>

      <!-- 前轮 -->
      <g class="pb-wheel pb-wheel--front">
        <circle class="pb-wheel__tire" cx="232" cy="136" r="34" />
        <circle class="pb-wheel__rim" cx="232" cy="136" r="27" />
        <g class="pb-wheel__spokes">
          <line x1="232" x2="232" y1="110" y2="162" />
          <line x1="206" x2="258" y1="136" y2="136" />
          <line x1="214" x2="250" y1="118" y2="154" />
          <line x1="250" x2="214" y1="118" y2="154" />
          <circle class="pb-wheel__reflector" cx="232" cy="115" r="2.5" />
        </g>
      </g>

      <!-- 车架 -->
      <g class="pb-frame">
        <path d="M96 136 L164 136" />
        <path d="M96 136 L146 92" />
        <path d="M146 92 L164 136" />
        <path d="M146 92 L212 86" />
        <path d="M164 136 L212 86" />
        <path d="M212 86 Q222 112 232 136" />
        <path d="M212 86 L216 74 Q214 66 204 68" />
      </g>
      <path class="pb-saddle" d="M132 94 Q146 86 160 92 L158 98 L134 98 Z" />

      <!-- 链条 -->
      <g class="pb-chain">
        <line x1="100" x2="160" y1="131" y2="131" />
        <line x1="100" x2="160" y1="141" y2="141" />
      </g>

      <!-- 曲柄与踏板 -->
      <g class="pb-crank">
        <line x1="164" x2="180" y1="136" y2="136" />
        <rect class="pb-pedal" x="173" y="134" width="14" height="4" rx="2" />
        <line x1="164" x2="148" y1="136" y2="136" />
        <rect class="pb-pedal" x="141" y="134" width="14" height="4" rx="2" />
      </g>

      <!-- 骑手 -->
      <g class="pb-rider">
        <g class="pb-leg pb-leg--b">
          <path
            class="pb-leg__motion"
            d="M136 86 L161.8 104.9 L148 136 l8 -1"
          />
        </g>
        <g class="pb-leg pb-leg--a">
          <path class="pb-leg__motion" d="M150 88 L178.8 102 L180 136 l8 -1" />
        </g>

        <g class="pb-rider__body">
          <!-- 尾羽 -->
          <path class="pb-body" d="M132 84 L112 90 Q122 96 134 90 Z" />

          <!-- 身体 -->
          <ellipse
            class="pb-body"
            cx="150"
            cy="70"
            rx="25"
            ry="24"
            transform="rotate(-12 150 70)"
          />

          <!-- 翅膀 -->
          <g class="pb-wing">
            <path
              class="pb-body"
              d="M138 60 Q156 54 168 64 Q174 76 160 82 Q142 84 134 72 Z"
            />
            <path class="pb-wing-lines" d="M142 68 Q152 66 160 70" />
          </g>

          <!-- 搭在车把上的翅膀 -->
          <path class="pb-arm" d="M168 74 Q186 72 202 70" />

          <!-- 脖子、头、喙 -->
          <path class="pb-neck" d="M162 62 Q192 52 202 38" />
          <g class="pb-head">
            <path
              class="pb-crest"
              d="M206 29 Q199 22 192 24 Q199 28 201 32 Z"
            />
            <circle class="pb-body" cx="212" cy="36" r="11" />
            <path class="pb-beak" d="M220 31 L264 42 L261 47 L220 40 Z" />
            <path class="pb-nostril" d="M229 35 Q234 36 238 38" />
            <path
              class="pb-pouch"
              d="M220 40 L261 47 Q262 56 246 59 Q231 59 220 45 Z"
            />
            <circle class="pb-eye" cx="218" cy="32" r="2.2" />
            <circle class="pb-glint" cx="219" cy="31" r="0.8" />
          </g>
        </g>
      </g>
    </svg>
  </div>
</template>

<style scoped>
.pelican-bike {
  --pb-beak: #f6a623;
  --pb-body: #fff;
  --pb-body-shade: #a6b9cc;
  --pb-frame: #2f6f8f;
  --pb-glint: #fff;
  --pb-ground: #cbd5e1;
  --pb-leg: #e79612;
  --pb-motion: #94a3b8;
  --pb-pouch: #fbc86b;
  --pb-cycle: 1.1s;
  --pb-chain-cycle: 0.275s;
  --pb-road-cycle: 0.55s;
  --pb-streak-cycle: 1.32s;
  --pb-wheel-cycle: 0.73s;
  --pb-wheel: #46536b;

  display: flex;
  align-items: center;
  justify-content: center;
  width: clamp(280px, 24vw, 420px);
  aspect-ratio: 8 / 5;
}

.pelican-bike__svg {
  display: block;
  width: 100%;
  height: 100%;
  overflow: visible;
}

.pb-body {
  fill: var(--pb-body);
  stroke: var(--pb-body-shade);
  stroke-width: 2;
}

.pb-glint {
  fill: var(--pb-glint);
}

.pb-eye {
  fill: #2c3e50;
}

.pb-crest {
  fill: var(--pb-body);
  stroke: var(--pb-body-shade);
  stroke-width: 1.5;
  stroke-linejoin: round;
}

.pb-beak {
  fill: var(--pb-beak);
}

.pb-nostril {
  fill: none;
  stroke: #d98a0f;
  stroke-width: 1.2;
  stroke-linecap: round;
}

.pb-pouch {
  fill: var(--pb-pouch);
  transform-origin: 244px 38px;
  transform-box: view-box;
  animation: pb-pouch var(--pb-cycle) ease-in-out infinite;
}

.pb-neck {
  fill: none;
  stroke: var(--pb-body);
  stroke-width: 13;
  stroke-linecap: round;
}

.pb-arm {
  fill: none;
  stroke: var(--pb-body);
  stroke-width: 7;
  stroke-linecap: round;
}

.pb-head {
  transform-origin: 194px 44px;
  transform-box: view-box;
  animation: pb-nod var(--pb-cycle) ease-in-out infinite;
}

.pb-wing {
  transform-origin: 144px 68px;
  transform-box: view-box;
  animation: pb-wing calc(var(--pb-cycle) / 2) ease-in-out infinite;
}

.pb-wing-lines {
  fill: none;
  stroke: var(--pb-body-shade);
  stroke-width: 1.5;
  stroke-linecap: round;
}

.pb-rider__body {
  filter: drop-shadow(0 1px 3px rgb(15 23 42 / 16%));
  transform-origin: 150px 70px;
  transform-box: view-box;
  animation: pb-bob calc(var(--pb-cycle) / 2) ease-in-out infinite;
}

.pb-leg {
  fill: none;
  stroke: var(--pb-leg);
  stroke-width: 4.5;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.pb-leg--a .pb-leg__motion {
  animation: pb-pedal-a var(--pb-cycle) linear infinite;
}

.pb-leg--b {
  opacity: 0.82;
}

.pb-leg--b .pb-leg__motion {
  animation: pb-pedal-b var(--pb-cycle) linear infinite;
}

.pb-frame {
  fill: none;
  stroke: var(--pb-frame);
  stroke-width: 5;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.pb-saddle {
  fill: var(--pb-wheel);
}

.pb-chain {
  opacity: 0.6;
  stroke: var(--pb-wheel);
  stroke-width: 1.5;
}

.pb-chain line {
  stroke-dasharray: 3 4;
  animation: pb-chain var(--pb-chain-cycle) linear infinite;
}

.pb-crank {
  stroke: var(--pb-wheel);
  stroke-width: 4;
  stroke-linecap: round;
  transform-origin: 164px 136px;
  transform-box: view-box;
  animation: pb-spin var(--pb-cycle) linear infinite;
}

.pb-pedal {
  fill: var(--pb-wheel);
  stroke: none;
  transform-origin: center;
  transform-box: fill-box;
  animation: pb-counter-spin var(--pb-cycle) linear infinite;
}

.pb-wheel__tire {
  fill: none;
  stroke: var(--pb-wheel);
  stroke-width: 4.5;
}

.pb-wheel__rim {
  opacity: 0.5;
  fill: none;
  stroke: var(--pb-wheel);
  stroke-width: 1.5;
}

.pb-wheel__spokes {
  opacity: 0.7;
  stroke: var(--pb-wheel);
  stroke-width: 1.5;
  stroke-linecap: round;
  transform-origin: 96px 136px;
  transform-box: view-box;
  animation: pb-spin var(--pb-wheel-cycle) linear infinite;
}

.pb-wheel__reflector {
  fill: var(--pb-beak);
  stroke: var(--pb-wheel);
  stroke-width: 1;
}

.pb-wheel--front .pb-wheel__spokes {
  transform-origin: 232px 136px;
}

.pb-ground {
  fill: none;
  stroke: var(--pb-ground);
  stroke-width: 3;
  stroke-linecap: round;
}

.pb-road {
  fill: none;
  stroke: var(--pb-motion);
  stroke-width: 3;
  stroke-linecap: round;
  stroke-dasharray: 10 14;
  animation: pb-road var(--pb-road-cycle) linear infinite;
}

.pb-shadow {
  opacity: 0.1;
  fill: var(--pb-wheel);
  transform-origin: center;
  transform-box: fill-box;
  animation: pb-shadow calc(var(--pb-cycle) / 2) ease-in-out infinite;
}

.pb-streak {
  opacity: 0;
  stroke: var(--pb-motion);
  stroke-width: 3;
  stroke-linecap: round;
  animation: pb-streak var(--pb-streak-cycle) linear infinite;
}

.pb-streak--2 {
  animation-delay: -0.44s;
}

.pb-streak--3 {
  animation-delay: -0.88s;
}

:global(.dark) .pelican-bike {
  --pb-body: #eef2f6;
  --pb-body-shade: #c3cfdd;
  --pb-frame: #5aa2c4;
  --pb-ground: #334155;
  --pb-motion: #64748b;
  --pb-wheel: #94a3b8;
}

@media (prefers-reduced-motion: reduce) {
  .pelican-bike * {
    animation: none !important;
  }
}

@keyframes pb-spin {
  100% {
    transform: rotate(360deg);
  }
}

@keyframes pb-counter-spin {
  100% {
    transform: rotate(-360deg);
  }
}

@keyframes pb-pedal-a {
  0%,
  100% {
    d: path('M150 88L178.8 102L180 136l8 -1');
  }

  6.25% {
    d: path('M150 88L174.7 108.4L178.8 142.1l8 -1');
  }

  12.5% {
    d: path('M150 88L168.7 114L175.3 147.3l8 -1');
  }

  18.75% {
    d: path('M150 88L161.2 118L170.1 150.8l8 -1');
  }

  25% {
    d: path('M150 88L160.7 118.2L164 152l8 -1');
  }

  31.25% {
    d: path('M150 88L163.1 117.2L157.9 150.8l8 -1');
  }

  37.5% {
    d: path('M150 88L165.7 115.9L152.7 147.3l8 -1');
  }

  43.75% {
    d: path('M150 88L168.5 114.1L149.2 142.1l8 -1');
  }

  50% {
    d: path('M150 88L171.6 111.6L148 136l8 -1');
  }

  56.25% {
    d: path('M150 88L175.1 107.8L149.2 129.9l8 -1');
  }

  62.5% {
    d: path('M150 88L178.5 102.6L152.7 124.7l8 -1');
  }

  68.75% {
    d: path('M150 88L180.9 96.2L157.9 121.2l8 -1');
  }

  75% {
    d: path('M150 88L181.9 91.1L164 120l8 -1');
  }

  81.25% {
    d: path('M150 88L182 89.3L170.1 121.2l8 -1');
  }

  87.5% {
    d: path('M150 88L181.8 91.3L175.3 124.7l8 -1');
  }

  93.75% {
    d: path('M150 88L181 95.9L178.8 129.9l8 -1');
  }
}

@keyframes pb-pedal-b {
  0%,
  100% {
    d: path('M136 86L161.8 104.9L148 136l8 -1');
  }

  6.25% {
    d: path('M136 86L164.9 99.7L149.2 129.9l8 -1');
  }

  12.5% {
    d: path('M136 86L167 93.9L152.7 124.7l8 -1');
  }

  18.75% {
    d: path('M136 86L167.9 88.7L157.9 121.2l8 -1');
  }

  25% {
    d: path('M136 86L168 86.2L164 120l8 -1');
  }

  31.25% {
    d: path('M136 86L168 87.3L170.1 121.2l8 -1');
  }

  37.5% {
    d: path('M136 86L167.5 91.6L175.3 124.7l8 -1');
  }

  43.75% {
    d: path('M136 86L165.4 98.6L178.8 129.9l8 -1');
  }

  50% {
    d: path('M136 86L157.3 110.3L180 136l8 -1');
  }

  56.25% {
    d: path('M136 86L156.8 113.3L178.8 142.1l8 -1');
  }

  62.5% {
    d: path('M136 86L155.2 115.9L175.3 147.3l8 -1');
  }

  68.75% {
    d: path('M136 86L152.6 117.6L170.1 150.8l8 -1');
  }

  75% {
    d: path('M136 86L149.6 118.2L164 152l8 -1');
  }

  81.25% {
    d: path('M136 86L146.6 117.5L157.9 150.8l8 -1');
  }

  87.5% {
    d: path('M136 86L152.7 113.3L152.7 147.3l8 -1');
  }

  93.75% {
    d: path('M136 86L158 109.3L149.2 142.1l8 -1');
  }
}

@keyframes pb-wing {
  0%,
  100% {
    transform: rotate(0deg);
  }

  50% {
    transform: rotate(-3deg);
  }
}

@keyframes pb-bob {
  0%,
  100% {
    transform: translateY(0);
  }

  50% {
    transform: translateY(-1.8px);
  }
}

@keyframes pb-nod {
  0%,
  100% {
    transform: rotate(-2deg);
  }

  50% {
    transform: rotate(3deg);
  }
}

@keyframes pb-pouch {
  0%,
  100% {
    transform: scaleY(1);
  }

  50% {
    transform: scaleY(1.04);
  }
}

@keyframes pb-shadow {
  0%,
  100% {
    opacity: 0.12;
    transform: scaleX(1);
  }

  50% {
    opacity: 0.08;
    transform: scaleX(0.94);
  }
}

@keyframes pb-road {
  100% {
    stroke-dashoffset: -24;
  }
}

@keyframes pb-chain {
  100% {
    stroke-dashoffset: -14;
  }
}

@keyframes pb-streak {
  0% {
    opacity: 0;
    transform: translateX(26px);
  }

  35% {
    opacity: 0.75;
  }

  100% {
    opacity: 0;
    transform: translateX(-90px);
  }
}
</style>
