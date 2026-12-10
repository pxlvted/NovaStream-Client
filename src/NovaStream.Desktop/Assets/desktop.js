(options) => {
  const state = document.novaStreamDesktop ??= { style: new CSSStyleSheet(), playerReady: false };
  const rules = [];

  if (options.theme === 'dark' || options.theme === 'light') {
    rules.push(`:root { color-scheme: ${options.theme} !important; }
      .theme-toggle { display: none !important; }`);
  }

  if (/^#[0-9a-f]{6}$/i.test(options.accent)) {
    const accent = options.accent;
    const linear = (part) => {
      const value = Number.parseInt(part, 16) / 255;
      return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4;
    };
    const luminance = .2126 * linear(accent.slice(1, 3)) +
      .7152 * linear(accent.slice(3, 5)) + .0722 * linear(accent.slice(5, 7));
    const foreground = luminance > .179 ? '#000' : '#fff';
    rules.push(`:root {
        --red: ${accent};
        --red-hover: color-mix(in srgb, ${accent} 76%, var(--text));
        --accent: ${accent};
      }
      .button-primary, .button-primary:hover { color: ${foreground}; }
      .button-primary:hover { background: var(--red); filter: brightness(.94); }`);
  }

  const sidebarWidth = Number(options.sidebarWidth);
  if (Number.isInteger(sidebarWidth) && sidebarWidth >= 180 && sidebarWidth <= 320 && sidebarWidth !== 240)
    rules.push(`@media (min-width: 761px) { :root { --sidebar-width: ${sidebarWidth}px; } }`);

  if (options.compact) {
    rules.push(`@media (min-width: 761px) {
      .main-content { padding-inline: 18px; }
      .discovery-grid .content-card { flex-basis: 144px; padding: 8px; }
      .recent-grid { gap: 6px; }
      .sidebar-library-item { min-height: 44px; padding-block: 3px; }
      .playlist-track-row, .catalog-track-row { min-height: 44px; }
    }`);
  }

  if (options.reduceMotion) {
    rules.push(`*, *::before, *::after {
      animation-duration: .01ms !important;
      animation-iteration-count: 1 !important;
      transition-duration: .01ms !important;
      scroll-behavior: auto !important;
    }`);
  }

  state.style.replaceSync(rules.join('\n'));
  if (!document.adoptedStyleSheets.includes(state.style))
    document.adoptedStyleSheets.push(state.style);

  const audio = document.getElementById('audio');
  const volume = document.getElementById('volume-slider');
  if (state.playerReady || !audio || !volume)
    return;

  state.playerReady = true;
  const volumeKey = 'novastream-desktop-volume';
  try {
    const saved = localStorage.getItem(volumeKey);
    if (saved !== null && Number.isFinite(Number(saved))) {
      volume.value = saved;
      volume.dispatchEvent(new Event('input', { bubbles: true }));
    }
  } catch { /* Local storage may be disabled by Windows policy. */ }
  volume.addEventListener('input', () => {
    try { localStorage.setItem(volumeKey, volume.value); } catch { /* Session-only volume. */ }
  });

  if (!('mediaSession' in navigator))
    return;

  const media = navigator.mediaSession;
  const playerTitle = document.getElementById('player-title');
  const playerArtist = document.getElementById('player-artist');
  const play = document.getElementById('play-button');
  const previous = document.getElementById('previous-track-button');
  const next = document.getElementById('next-track-button');

  const seek = (position) => {
    if (Number.isFinite(audio.duration) && Number.isFinite(position))
      audio.currentTime = Math.max(0, Math.min(audio.duration, position));
  };

  const update = () => {
    if (!audio.getAttribute('src')) {
      media.metadata = null;
      media.playbackState = 'none';
      media.setPositionState();
      return;
    }
    const cover = document.querySelector('#player-cover img');
    media.metadata = new MediaMetadata({
      title: playerTitle.textContent,
      artist: playerArtist.textContent,
      artwork: cover?.src ? [{ src: cover.src }] : []
    });
    media.playbackState = audio.paused ? 'paused' : 'playing';
    if (Number.isFinite(audio.duration) && audio.duration > 0) {
      media.setPositionState({
        duration: audio.duration,
        position: Math.min(audio.currentTime, audio.duration),
        playbackRate: audio.playbackRate
      });
    }
    media.setActionHandler('previoustrack', previous.disabled ? null : () => previous.click());
    media.setActionHandler('nexttrack', next.disabled ? null : () => next.click());
  };

  media.setActionHandler('play', () => { if (audio.paused) play.click(); });
  media.setActionHandler('pause', () => audio.pause());
  media.setActionHandler('seekto', ({ seekTime }) => seek(seekTime));
  for (const event of ['play', 'pause', 'loadedmetadata', 'seeked', 'ended', 'emptied', 'ratechange'])
    audio.addEventListener(event, update);

  const queueObserver = new MutationObserver(update);
  for (const button of [previous, next])
    queueObserver.observe(button, { attributeFilter: ['disabled'] });
  update();
}
