import { useEffect, useRef, useState } from 'react';
import { animate } from 'framer-motion';

/**
 * Interpolates a numeric series toward `target` whenever `animateKey` changes
 * (e.g. an EQ preset switch). Any other target change snaps immediately.
 */
export function useAnimatedSeries(target: number[], animateKey: string, instant: boolean): number[] {
  const [shown, setShown] = useState(target);
  const current = useRef(target);
  const lastKey = useRef(animateKey);
  const sig = target.join(',');

  useEffect(() => {
    const from = current.current;
    const keyChanged = lastKey.current !== animateKey;
    lastKey.current = animateKey;
    if (!keyChanged || instant || from.length !== target.length) {
      current.current = target;
      setShown(target);
      return;
    }
    const controls = animate(0, 1, {
      duration: 0.5,
      ease: [0.22, 1, 0.36, 1],
      onUpdate: (t) => {
        const next = target.map((v, i) => from[i]! + (v - from[i]!) * t);
        current.current = next;
        setShown(next);
      }
    });
    return () => controls.stop();
  }, [sig, animateKey, instant]); // eslint-disable-line react-hooks/exhaustive-deps

  return shown;
}
