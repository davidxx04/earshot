<script module lang="ts">
  /** Drawn on a 24x24 grid. Solid icons are filled, the rest are strokes. */
  const solid = {
    play: 'M7.5 4.6v14.8a1 1 0 0 0 1.53.85l11.6-7.4a1 1 0 0 0 0-1.7L9.03 3.75A1 1 0 0 0 7.5 4.6z',
    pause: 'M6.5 4h3.2a.8.8 0 0 1 .8.8v14.4a.8.8 0 0 1-.8.8H6.5a.8.8 0 0 1-.8-.8V4.8a.8.8 0 0 1 .8-.8zm7.8 0h3.2a.8.8 0 0 1 .8.8v14.4a.8.8 0 0 1-.8.8h-3.2a.8.8 0 0 1-.8-.8V4.8a.8.8 0 0 1 .8-.8z',
    next: 'M4.5 5.2v13.6a.9.9 0 0 0 1.4.74l9.6-6.4v5.36a.9.9 0 0 0 .9.9h1.7a.9.9 0 0 0 .9-.9V5.5a.9.9 0 0 0-.9-.9h-1.7a.9.9 0 0 0-.9.9v5.36l-9.6-6.4a.9.9 0 0 0-1.4.74z',
    previous: 'M19.5 5.2v13.6a.9.9 0 0 1-1.4.74l-9.6-6.4v5.36a.9.9 0 0 1-.9.9H5.9a.9.9 0 0 1-.9-.9V5.5a.9.9 0 0 1 .9-.9h1.7a.9.9 0 0 1 .9.9v5.36l9.6-6.4a.9.9 0 0 1 1.4.74z',
    heartFilled: 'M12 20.6c-.3 0-.6-.1-.8-.25C6.4 16.9 3 13.6 3 9.6A5.1 5.1 0 0 1 12 6.4a5.1 5.1 0 0 1 9 3.2c0 4-3.4 7.3-8.2 10.75-.2.15-.5.25-.8.25z',
  } as const;
  const stroke = {
    skipBack: 'M18.5 5.5v13L8.5 12zM5.5 5.5v13',
    skipForward: 'M5.5 5.5v13L15.5 12zM18.5 5.5v13',
    heart: 'M12 19.8c-4.6-3.3-8-6.5-8-10.2a4.1 4.1 0 0 1 8-1.3 4.1 4.1 0 0 1 8 1.3c0 3.7-3.4 6.9-8 10.2z',
    shuffle: 'M3 7h3.2c1.6 0 3 .8 3.9 2.1l3.8 5.8c.9 1.3 2.3 2.1 3.9 2.1H21M18 4l3 3-3 3M18 14l3 3-3 3M3 17h3.2c1.6 0 3-.8 3.9-2.1M13.9 9.1c.9-1.3 2.3-2.1 3.9-2.1H21',
    repeat: 'M4 11V9.5A3.5 3.5 0 0 1 7.5 6H20M17 3l3 3-3 3M20 13v1.5a3.5 3.5 0 0 1-3.5 3.5H4M7 21l-3-3 3-3',
    tune: 'M4 7h10M18 7h2M16 4.5v5M4 17h2M10 17h10M8 14.5v5',
    repeatOne: 'M4 11V9.5A3.5 3.5 0 0 1 7.5 6H20M17 3l3 3-3 3M20 13v1.5a3.5 3.5 0 0 1-3.5 3.5H4M7 21l-3-3 3-3M11 10.6l1.5-.9v4.8',
    window: 'M3.5 6.5a2 2 0 0 1 2-2h13a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2zM8.5 20.5h7M8 8.5l4.2 5 .5-2.3 2.3-.4z',
    headphones: 'M4 17v-4.5a8 8 0 0 1 16 0V17M4 15.5a1.5 1.5 0 0 1 1.5-1.5h.5A1.5 1.5 0 0 1 7.5 15.5v3A1.5 1.5 0 0 1 6 20h-.5A1.5 1.5 0 0 1 4 18.5zM16.5 15.5A1.5 1.5 0 0 1 18 14h.5a1.5 1.5 0 0 1 1.5 1.5v3a1.5 1.5 0 0 1-1.5 1.5H18a1.5 1.5 0 0 1-1.5-1.5z',
    close: 'M6 6l12 12M18 6L6 18',
    keyboard: 'M3.5 8a2 2 0 0 1 2-2h13a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2zM7 10h.01M10.3 10h.01M13.7 10h.01M17 10h.01M7 14h.01M17 14h.01M10 14h4',
    enter: 'M19 6v5a3 3 0 0 1-3 3H5M9 10l-4 4 4 4',
    backspace: 'M9.2 6H19a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H9.2a2 2 0 0 1-1.5-.7L3 12l4.7-5.3A2 2 0 0 1 9.2 6zM12 9.7l4.6 4.6M16.6 9.7L12 14.3',
    fit: 'M4 9V5.5A1.5 1.5 0 0 1 5.5 4H9M15 4h3.5A1.5 1.5 0 0 1 20 5.5V9M20 15v3.5a1.5 1.5 0 0 1-1.5 1.5H15M9 20H5.5A1.5 1.5 0 0 1 4 18.5V15',
    check: 'M5 12.5l4.5 4.5L19 7.5',
    windows: 'M4 8.5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zM9 4h9a2 2 0 0 1 2 2v7.5',
    back: 'M15 5l-7 7 7 7',
    search: 'M10.5 17a6.5 6.5 0 1 0 0-13 6.5 6.5 0 0 0 0 13zM15.3 15.3L20 20',
    lists: 'M4 6h12M4 11h12M4 16h6M15.5 19.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM17.5 17.5V9.5l3 1',
    queue: 'M4 6h14M4 11h14M4 16h6M14 13.8v6.4l5-3.2z',
    settings:
      'M10.37 5.19L10.76 2.78L13.24 2.78L13.63 5.19L15.66 6.03L17.64 4.61L19.39 6.36L17.97 8.34L18.81 10.37L21.22 10.76L21.22 13.24L18.81 13.63L17.97 15.66L19.39 17.64L17.64 19.39L15.66 17.97L13.63 18.81L13.24 21.22L10.76 21.22L10.37 18.81L8.34 17.97L6.36 19.39L4.61 17.64L6.03 15.66L5.19 13.63L2.78 13.24L2.78 10.76L5.19 10.37L6.03 8.34L4.61 6.36L6.36 4.61L8.34 6.03zM14.8 12a2.8 2.8 0 1 1-5.6 0 2.8 2.8 0 0 1 5.6 0z',
    addToList: 'M4 6h12M4 11h12M4 16h7M17 14v6M14 17h6',
    note: 'M9 18.5a2.5 2.5 0 1 1-2.5-2.5A2.5 2.5 0 0 1 9 18.5zM9 18.5V5.5l10-2v12M19 15.5a2.5 2.5 0 1 1-2.5-2.5 2.5 2.5 0 0 1 2.5 2.5z',
  } as const;

  export type IconName = keyof typeof solid | keyof typeof stroke;
</script>

<script lang="ts">
  let { name, size = 24, weight = 1.4 }: { name: IconName; size?: number; weight?: number } = $props();
  const path = $derived(name in solid ? solid[name as keyof typeof solid] : stroke[name as keyof typeof stroke]);
  const filled = $derived(name in solid);
</script>

<svg
  viewBox="0 0 24 24"
  width={size}
  height={size}
  aria-hidden="true"
  fill={filled ? 'currentColor' : 'none'}
  stroke={filled ? 'none' : 'currentColor'}
  stroke-width={weight}
  stroke-linecap="round"
  stroke-linejoin="round"
>
  <path d={path} />
</svg>

<style>
  svg {
    display: block;
    flex: none;
  }
</style>
