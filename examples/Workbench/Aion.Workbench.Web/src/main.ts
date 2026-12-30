import { provideHttpClient } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { Workbench } from './app/workbench';

// Carry preferences across the rename before the first render.
for (const key of ['theme', 'sheet']) {
  const previous = localStorage.getItem(`chrono.${key}`);
  if (previous !== null) {
    if (localStorage.getItem(`aion.${key}`) === null) {
      localStorage.setItem(`aion.${key}`, previous);
    }
    localStorage.removeItem(`chrono.${key}`);
  }
}

document.documentElement.dataset['theme'] = localStorage.getItem('aion.theme')
  ?? (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');

bootstrapApplication(Workbench, { providers: [provideHttpClient()] })
  .catch(error => console.error(error));
