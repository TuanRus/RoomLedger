import { Environment } from './environment.model';

export const environment: Environment = {
  production: false,

  apiBaseUrl: 'http://localhost:5000/api/v1',

  dataSource: 'sample',
  localDev: false,

  // Sample data: sign-in is the stub in auth-rules.ts, Cognito is not called.
  cognito: { userPoolId: '', clientId: '' },
};
