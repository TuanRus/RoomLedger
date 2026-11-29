import { Environment } from './environment.model';

export const environment: Environment = {
  production: true,

  // The web app and the API share the CloudFront domain: /api/* goes to API Gateway (EdgeStack).
  apiBaseUrl: '/api/v1',

  dataSource: 'api',
  localDev: false,

  // Outputs UsersPoolId and UsersClientId of the stack roomledger-{stage}-auth.
  cognito: {
    userPoolId: 'YOUR_USERS_POOL_ID',
    clientId: 'YOUR_USERS_CLIENT_ID',
  },
};
