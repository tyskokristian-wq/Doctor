namespace PCDoctor.Gpu;

internal static class Shaders
{
    public const string FullscreenVs = """
        #version 330 core
        out vec2 vUv;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    /// <summary>Тяжёлая шейдерная сцена: рэймарчинг с мягкими тенями, AO и отражениями.</summary>
    public const string RaymarchFs = """
        #version 330 core
        in vec2 vUv;
        out vec4 fragColor;
        uniform float uTime;
        uniform vec2 uRes;

        float sdBox(vec3 p, vec3 b) { vec3 q = abs(p) - b; return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0) - 0.05; }
        float sdTorus(vec3 p, vec2 t) { vec2 q = vec2(length(p.xz) - t.x, p.y); return length(q) - t.y; }
        mat2 rot(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }

        vec2 map(vec3 p) {
            float floorD = p.y + 1.0 + 0.05 * sin(p.x * 2.0) * sin(p.z * 2.0);
            vec2 res = vec2(floorD, 1.0);
            vec3 q = p;
            vec2 cell = floor((q.xz + 2.0) / 4.0);
            q.xz = mod(q.xz + 2.0, 4.0) - 2.0;
            float h = fract(sin(dot(cell, vec2(12.9898, 78.233))) * 43758.5453);
            vec3 b = q - vec3(0.0, 0.2 + 0.4 * sin(uTime + h * 6.28), 0.0);
            b.xz *= rot(uTime * 0.5 + h * 3.0);
            b.xy *= rot(uTime * 0.3);
            float d1 = sdBox(b, vec3(0.45 + 0.2 * h));
            float d2 = length(q - vec3(0.0, 1.4 + 0.3 * cos(uTime * 1.3 + h * 5.0), 0.0)) - 0.35;
            vec3 t = q; t.yz *= rot(1.57 + uTime * 0.4 + h);
            float d3 = sdTorus(t - vec3(0.0, 0.0, 0.0), vec2(0.9, 0.08));
            float obj = min(min(d1, d2), d3);
            if (obj < res.x) res = vec2(obj, 2.0 + h);
            return res;
        }

        vec3 normal(vec3 p) {
            const vec2 e = vec2(0.0015, 0.0);
            return normalize(vec3(map(p + e.xyy).x - map(p - e.xyy).x,
                                  map(p + e.yxy).x - map(p - e.yxy).x,
                                  map(p + e.yyx).x - map(p - e.yyx).x));
        }

        float softShadow(vec3 ro, vec3 rd) {
            float res = 1.0, t = 0.02;
            for (int i = 0; i < 40; i++) {
                float h = map(ro + rd * t).x;
                res = min(res, 10.0 * h / t);
                t += clamp(h, 0.02, 0.4);
                if (res < 0.002 || t > 18.0) break;
            }
            return clamp(res, 0.0, 1.0);
        }

        float ao(vec3 p, vec3 n) {
            float occ = 0.0, sca = 1.0;
            for (int i = 0; i < 6; i++) {
                float h = 0.01 + 0.12 * float(i);
                occ += (h - map(p + n * h).x) * sca;
                sca *= 0.9;
            }
            return clamp(1.0 - 2.5 * occ, 0.0, 1.0);
        }

        vec2 march(vec3 ro, vec3 rd, int steps) {
            float t = 0.0; float m = -1.0;
            for (int i = 0; i < steps; i++) {
                vec2 h = map(ro + rd * t);
                if (h.x < 0.0008 * t) { m = h.y; break; }
                t += h.x * 0.9;
                if (t > 40.0) break;
            }
            return vec2(t, m);
        }

        vec3 shade(vec3 ro, vec3 rd, vec2 hit, out vec3 pos, out vec3 nor, out float refl) {
            vec3 sky = mix(vec3(0.55, 0.7, 0.95), vec3(0.1, 0.2, 0.45), clamp(rd.y * 2.0, 0.0, 1.0));
            refl = 0.0;
            if (hit.y < 0.0) { pos = ro + rd * 40.0; nor = vec3(0.0, 1.0, 0.0); return sky; }
            pos = ro + rd * hit.x;
            nor = normal(pos);
            vec3 lig = normalize(vec3(0.6, 0.7, -0.4));
            vec3 col;
            if (hit.y < 1.5) {
                float chk = mod(floor(pos.x) + floor(pos.z), 2.0);
                col = mix(vec3(0.15), vec3(0.4), chk);
                refl = 0.35;
            } else {
                float h = hit.y - 2.0;
                col = 0.5 + 0.5 * cos(6.28 * (h + vec3(0.0, 0.33, 0.67)));
                refl = 0.2;
            }
            float dif = clamp(dot(nor, lig), 0.0, 1.0) * softShadow(pos + nor * 0.01, lig);
            float occ = ao(pos, nor);
            vec3 hal = normalize(lig - rd);
            float spe = pow(clamp(dot(nor, hal), 0.0, 1.0), 48.0) * dif;
            vec3 lin = dif * vec3(1.3, 1.2, 1.0) + occ * 0.35 * sky + occ * 0.15 * vec3(0.4, 0.3, 0.2);
            col = col * lin + spe;
            return mix(col, sky, 1.0 - exp(-0.002 * hit.x * hit.x));
        }

        void main() {
            vec2 uv = (vUv * uRes - 0.5 * uRes) / uRes.y;
            vec3 ro = vec3(6.0 * sin(uTime * 0.15), 2.2 + sin(uTime * 0.3) * 0.6, uTime * 1.5);
            vec3 ta = ro + vec3(sin(uTime * 0.2), -0.35, 1.0);
            vec3 ww = normalize(ta - ro), uu = normalize(cross(ww, vec3(0, 1, 0))), vv = cross(uu, ww);
            vec3 rd = normalize(uv.x * uu + uv.y * vv + 1.6 * ww);

            vec3 pos, nor; float refl;
            vec2 hit = march(ro, rd, 140);
            vec3 col = shade(ro, rd, hit, pos, nor, refl);
            if (refl > 0.0 && hit.y > 0.0) {
                vec3 rd2 = reflect(rd, nor);
                vec3 p2, n2; float r2;
                vec2 hit2 = march(pos + nor * 0.02, rd2, 70);
                col = mix(col, shade(pos + nor * 0.02, rd2, hit2, p2, n2, r2), refl);
            }
            col = pow(col, vec3(0.4545));
            fragColor = vec4(col, 1.0);
        }
        """;

    /// <summary>Геометрическая сцена: сотни тысяч анимированных кубов, освещение от нескольких источников.</summary>
    public const string InstancedVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        uniform mat4 uViewProj;
        uniform float uTime;
        uniform int uSide;
        out vec3 vNormal;
        out vec3 vWorld;
        out vec3 vColor;
        mat3 rotY(float a) { float c = cos(a), s = sin(a); return mat3(c, 0, -s, 0, 1, 0, s, 0, c); }
        mat3 rotX(float a) { float c = cos(a), s = sin(a); return mat3(1, 0, 0, 0, c, s, 0, -s, c); }
        void main() {
            int id = gl_InstanceID;
            float x = float(id % uSide) - float(uSide) * 0.5;
            float z = float(id / uSide) - float(uSide) * 0.5;
            float d = length(vec2(x, z));
            float y = sin(d * 0.25 - uTime * 2.0) * 3.0 + cos(x * 0.1 + uTime) * 1.5;
            mat3 r = rotY(uTime + float(id) * 0.01) * rotX(uTime * 0.7 + d * 0.05);
            vec3 world = r * (aPos * 0.4) + vec3(x * 1.1, y, z * 1.1);
            vNormal = r * aNormal;
            vWorld = world;
            vColor = 0.5 + 0.5 * cos(vec3(0.0, 2.0, 4.0) + d * 0.05 + uTime * 0.5);
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;

    public const string LitFs = """
        #version 330 core
        in vec3 vNormal;
        in vec3 vWorld;
        in vec3 vColor;
        out vec4 fragColor;
        uniform vec3 uCam;
        uniform float uTime;
        void main() {
            vec3 n = normalize(vNormal);
            vec3 v = normalize(uCam - vWorld);
            vec3 col = vColor * 0.08;
            for (int i = 0; i < 6; i++) {
                float a = uTime * 0.5 + float(i) * 1.047;
                vec3 lp = vec3(cos(a) * 60.0, 12.0 + 4.0 * sin(a * 2.0), sin(a) * 60.0);
                vec3 lc = 0.5 + 0.5 * cos(vec3(0.0, 2.0, 4.0) + float(i));
                vec3 l = lp - vWorld;
                float dist = length(l);
                l /= dist;
                float att = 1.0 / (1.0 + 0.0008 * dist * dist);
                float dif = max(dot(n, l), 0.0);
                float spe = pow(max(dot(n, normalize(l + v)), 0.0), 32.0);
                col += (vColor * dif + spe * 0.6) * lc * att * 1.6;
            }
            float fog = 1.0 - exp(-0.00012 * dot(vWorld - uCam, vWorld - uCam));
            col = mix(col, vec3(0.05, 0.07, 0.12), fog);
            fragColor = vec4(pow(col, vec3(0.4545)), 1.0);
        }
        """;

    /// <summary>Частицы с позициями, рассчитанными на процессоре.</summary>
    public const string ParticleVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec4 aInst; // xyz — позиция, w — цвет/размер
        uniform mat4 uViewProj;
        uniform float uTime;
        out vec3 vNormal;
        out vec3 vWorld;
        out vec3 vColor;
        void main() {
            float s = 0.15 + 0.1 * fract(aInst.w * 7.0);
            vec3 world = aPos * s + aInst.xyz;
            vNormal = aNormal;
            vWorld = world;
            vColor = 0.5 + 0.5 * cos(vec3(0.0, 2.0, 4.0) + aInst.w * 6.28);
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;

    /// <summary>Отдельные «объекты» сцены — по одному draw call на объект (нагрузка на драйвер/CPU).</summary>
    public const string ObjectVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        uniform mat4 uViewProj;
        uniform vec4 uObj; // xyz — позиция, w — масштаб
        uniform vec3 uColor;
        out vec3 vNormal;
        out vec3 vWorld;
        out vec3 vColor;
        void main() {
            vec3 world = aPos * uObj.w + uObj.xyz;
            vNormal = aNormal;
            vWorld = world;
            vColor = uColor;
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;
}
