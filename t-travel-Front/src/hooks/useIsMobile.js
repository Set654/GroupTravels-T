import { useSyncExternalStore } from 'react';

// Keep in sync with the @media query in styles/mobile.css.
const query = '(max-width: 768px)';
function subscribe(callback) {
  const media = window.matchMedia(query);
  media.addEventListener('change', callback);
  return () => media.removeEventListener('change', callback);
}
export default function useIsMobile() {
  return useSyncExternalStore(subscribe, () => window.matchMedia(query).matches, () => false);
}
