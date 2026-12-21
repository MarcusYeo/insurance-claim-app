export const API_BASE = 'http://localhost:5080/api/v1';

export const DEMO_ACCOUNTS = [
  {
    role: 'CUSTOMER',
    label: 'Customer',
    name: 'Aisha Rahman',
    email: 'aisha.rahman@example.com',
    password: 'Customer@123',
    description: 'Malaysia · motor + property policies',
    icon: 'person',
  },
  {
    role: 'CLAIMS_OFFICER',
    label: 'Claims Officer',
    name: 'Daniel Lim',
    email: 'daniel.lim@chubb.com',
    password: 'Officer@123',
    description: 'APAC · 50,000 MYR approval limit',
    icon: 'badge',
  },
  {
    role: 'CLAIMS_MANAGER',
    label: 'Claims Manager',
    name: 'Sarah Tan',
    email: 'sarah.tan@chubb.com',
    password: 'Manager@123',
    description: 'APAC · exposure & oversight',
    icon: 'insights',
  },
] as const;
