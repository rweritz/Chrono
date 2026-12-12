import { provideHttpClient } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { Workbench } from './app/workbench';

bootstrapApplication(Workbench, { providers: [provideHttpClient()] })
  .catch(error => console.error(error));
