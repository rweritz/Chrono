import { provideHttpClient } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { Workbench } from './app/workbench';

document.documentElement.dataset['theme'] = localStorage.getItem('chrono.theme')
  ?? (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');

bootstrapApplication(Workbench, { providers: [provideHttpClient()] })
  .catch(error => console.error(error));
