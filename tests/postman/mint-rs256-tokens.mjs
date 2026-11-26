import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const result = {};
  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg.startsWith('--') && i + 1 < argv.length) {
      result[arg.slice(2)] = argv[i + 1];
      i += 1;
    }
  }
  return result;
}

function base64Url(input) {
  return Buffer.from(input)
    .toString('base64')
    .replace(/=+$/g, '')
    .replace(/\+/g, '-')
    .replace(/\//g, '_');
}

function signRs256Jwt(privateKeyPem, payload) {
  const now = Math.floor(Date.now() / 1000);
  const fullPayload = {
    iss: 'saas-identity',
    aud: 'vital-saas',
    jti: crypto.randomUUID(),
    iat: now,
    nbf: now - 5,
    exp: now + 900,
    ...payload,
  };
  const headerEncoded = base64Url(JSON.stringify({ alg: 'RS256', typ: 'JWT' }));
  const payloadEncoded = base64Url(JSON.stringify(fullPayload));
  const signingInput = `${headerEncoded}.${payloadEncoded}`;
  const signature = crypto.sign('RSA-SHA256', Buffer.from(signingInput, 'utf8'), privateKeyPem);
  return `${signingInput}.${base64Url(signature)}`;
}

const args = parseArgs(process.argv.slice(2));
const privateKeyPath = args['private-key'];
if (!privateKeyPath) {
  console.error('Uso: node mint-rs256-tokens.mjs --private-key <ruta-private.pem> [--base-url http://127.0.0.1:8085] [--out ruta.json]');
  process.exit(1);
}

const privateKeyPem = fs.readFileSync(path.resolve(privateKeyPath), 'utf8');
const baseUrl = args['base-url'] || 'http://127.0.0.1:8085';
const outPath = args.out;

const personas = {
  adminNorteToken: { sub: '20000000-0000-0000-0000-000000000002', tenant_id: '10000000-0000-0000-0000-000000000001', role: 'ADMIN_CLINICA', full_name: 'Lic. Mariana Paredes', email: 'admin@norte.vital.demo' },
  auxNorteToken: { sub: '20000000-0000-0000-0000-000000000005', tenant_id: '10000000-0000-0000-0000-000000000001', role: 'AUXILIAR', full_name: 'Enf. Clara Ramírez', email: 'aux.ramirez@norte.vital.demo' },
  mendozaToken: { sub: '20000000-0000-0000-0000-000000000003', tenant_id: '10000000-0000-0000-0000-000000000001', role: 'ESPECIALISTA', full_name: 'Dra. Sofía Mendoza', email: 'dra.mendoza@norte.vital.demo' },
  salazarToken: { sub: '20000000-0000-0000-0000-000000000004', tenant_id: '10000000-0000-0000-0000-000000000001', role: 'ESPECIALISTA', full_name: 'Dr. Mateo Salazar', email: 'dr.salazar@norte.vital.demo' },
  superAdminToken: { sub: '20000000-0000-0000-0000-000000000001', role: 'SUPER_ADMIN', full_name: 'Operador Plataforma SaaS', email: 'superadmin@vital.demo' },
  adminValleToken: { sub: '20000000-0000-0000-0000-000000000007', tenant_id: '10000000-0000-0000-0000-000000000002', role: 'ADMIN_CLINICA', full_name: 'Ing. Rodrigo Téllez', email: 'admin@valle.vital.demo' },
  mendozaValleToken: { sub: '20000000-0000-0000-0000-000000000008', tenant_id: '10000000-0000-0000-0000-000000000002', role: 'ESPECIALISTA', full_name: 'Dra. Sofía Mendoza (Valle)', email: 'dra.mendoza@valle.vital.demo' },
};

const env = {
  name: 'Vital - saas-documents Local (RS256)',
  values: [
    { key: 'baseUrl', value: baseUrl, enabled: true },
    ...Object.entries(personas).map(([key, claims]) => ({
      key,
      value: signRs256Jwt(privateKeyPem, claims),
      enabled: true,
    })),
  ],
};

const json = JSON.stringify(env, null, 2);
if (outPath) {
  fs.writeFileSync(path.resolve(outPath), json, 'utf8');
} else {
  process.stdout.write(json);
}
