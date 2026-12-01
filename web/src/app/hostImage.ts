import { loadBlob } from '../lib/api';

/** Shows an image of the PC, which comes through the connection to it and not from an address. Hidden if it does not come. */
export function hostImage(image: HTMLImageElement, path: string): { destroy(): void } {
  let url: string | null = null;
  let gone = false;
  image.style.visibility = 'hidden';
  void loadBlob(path).then((blob) => {
    if (blob && !gone) {
      url = URL.createObjectURL(blob);
      image.src = url;
      image.style.visibility = 'visible';
    }
  });
  return {
    destroy() {
      gone = true;
      if (url) {
        URL.revokeObjectURL(url);
      }
    },
  };
}
