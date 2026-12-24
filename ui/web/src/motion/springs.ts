import type { Transition } from 'framer-motion';

/** Damped gallery springs: crisp settle, zero floaty overshoot. */
export const DETENT_SPRING: Transition = { type: 'spring', stiffness: 460, damping: 36, mass: 0.8 };

export const CHASSIS_SPRING: Transition = { type: 'spring', stiffness: 320, damping: 34, mass: 0.95 };

export const CEREMONY_SPRING: Transition = { type: 'spring', stiffness: 240, damping: 28, mass: 1 };

/** Segmented-capsule slider: soft damped glide. */
export const GLIDE_SPRING: Transition = { type: 'spring', stiffness: 380, damping: 34, mass: 0.9 };

export const INSTANT_TRANSITION: Transition = { duration: 0.05 };

export function pickMotion(competitiveMode: boolean, normal: Transition): Transition {
  return competitiveMode ? INSTANT_TRANSITION : normal;
}
