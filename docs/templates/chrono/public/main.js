export default {
  start() {
    const button = document.querySelector('.demo button');
    button?.addEventListener('click', () => {
      const player = document.createElement('iframe');
      player.title = 'Chrono demonstration';
      player.src = 'https://www.youtube-nocookie.com/embed/' + button.dataset.video + '?autoplay=1&cc_load_policy=1';
      player.allow = 'autoplay; encrypted-media; picture-in-picture';
      player.allowFullscreen = true;
      button.replaceWith(player);
      player.focus();
    });
  }
};
