#version 330 core

in vec2 out_texture;
in vec3 out_fragPos;
in vec3 out_normal;

out vec4 FragColor;

uniform sampler2D imagem;

// posicao da camera (observador), usada no calculo especular
uniform vec3 viewPos;

// material PROPRIO de cada objeto (definido por objeto na chamada de desenho,
// NAO lido de arquivos .mtl). Cada objeto tem seus proprios coeficientes de
// reflexao difusa (matKd) e especular (matKs), em RGB, e o seu expoente
// especular (matShininess). Assim cada objeto reage a luz de forma diferente.
uniform vec3 matKd;          // reflexao difusa do material (RGB)
uniform vec3 matKs;          // reflexao especular do material (RGB)
uniform float matShininess;  // expoente especular do material

// luz pontual (fogueira)
struct PointLight {
    vec3 position;
    float constant;
    float linear;
    float quadratic;
    vec3 diffuse;
    vec3 specular;
};
uniform PointLight pointLight;

// segunda luz pontual (lanterna), branca, dentro da casa
uniform PointLight pointLight2;

// terceira luz pontual: LED vermelho na coleira do urso. Acompanha o urso
// e nao tem contencao (e uma luz externa, fraca, de curto alcance).
uniform PointLight pointLight3;

// luz ambiente global: termo constante aplicado a toda a cena, independente
// da fogueira. Garante que o ambiente externo nao fique totalmente preto sem
// uma luz direcional (sol). Nao sofre atenuacao nem contencao na casa.
uniform vec3 ambienteGlobal;

// liga/desliga a iluminacao (ex.: skybox nao deve ser iluminada)
uniform bool useLighting;

// quando true, ignora a textura e usa 'solidColor' como cor base (objetos
// sem textura, como a lanterna, que tem apenas cor de material no .mtl).
// 'solidAlpha' permite materiais translucidos (ex.: o vidro da lanterna).
uniform bool useSolidColor;
uniform vec3 solidColor;
uniform float solidAlpha;

// contencao da luz da fogueira dentro da casa: a luz pontual so afeta
// fragmentos dentro deste volume (AABB do interior da casa). Isso evita
// que a luz "atravesse" as paredes e ilumine o lado de fora.
uniform bool pointLightConfined;  // se true, aplica a contencao a fogueira
uniform vec3 roomMin;             // canto minimo do volume da fogueira (terreo)
uniform vec3 roomMax;             // canto maximo do volume da fogueira (terreo)

// contencao da luz da lanterna: usa um volume proprio (ex.: o segundo andar),
// independente do volume da fogueira.
uniform bool pointLight2Confined; // se true, aplica a contencao a lanterna
uniform vec3 room2Min;            // canto minimo do volume da lanterna
uniform vec3 room2Max;            // canto maximo do volume da lanterna

// EXCLUSAO do LED da tornozeleira: ao contrario das luzes acima (que ficam
// contidas DENTRO de um volume), a luz do LED e externa e NAO deve iluminar o
// interior da casa. Por isso ela e ANULADA quando o fragmento esta dentro deste
// volume (a casa). E o inverso da contencao: 1 - fatorDentroDoVolume(casa).
uniform bool pointLight3Excluded; // se true, anula o LED dentro do volume da casa
uniform vec3 casaMin;             // canto minimo do volume da casa
uniform vec3 casaMax;             // canto maximo do volume da casa

// retorna 1.0 dentro do volume [minimo, maximo] e cai suavemente ate 0.0 nas
// bordas (evita uma transicao dura na parede). 'margem' controla a largura da
// transicao.
float fatorDentroDoVolume(vec3 p, vec3 minimo, vec3 maximo)
{
    float margem = 0.25;
    vec3 dMin = (p - minimo) / margem;           // >0 dentro pela face minima
    vec3 dMax = (maximo - p) / margem;           // >0 dentro pela face maxima
    vec3 f = clamp(min(dMin, dMax), 0.0, 1.0);   // por eixo
    f = f * f * (3.0 - 2.0 * f);                 // smoothstep manual
    return f.x * f.y * f.z;                      // dentro de todos os eixos
}

vec3 CalcPointLight(PointLight light, vec3 normal, vec3 fragPos, vec3 viewDir, vec3 texColor)
{
    vec3 lightDir = normalize(light.position - fragPos);
    // difusa
    float diff = max(dot(normal, lightDir), 0.0);
    // especular (usa o expoente proprio do material)
    vec3 reflectDir = reflect(-lightDir, normal);
    float spec = pow(max(dot(viewDir, reflectDir), 0.0), matShininess);
    // atenuacao por distancia
    float distance = length(light.position - fragPos);
    float attenuation = 1.0 / (light.constant + light.linear * distance + light.quadratic * (distance * distance));

    // cada componente usa o coeficiente de reflexao PROPRIO do material:
    //   - difusa modula a cor base (textura) pela reflexao difusa matKd
    //   - especular usa a reflexao especular matKs (brilho proprio do material)
    // NAO ha termo ambiente por luz pontual: um ambiente proprio da luz seria
    // orientacao-independente e iluminaria ate superficies viradas para o lado
    // OPOSTO da luz (ex.: o telhado externo), deixando uma "sobra" de luz onde
    // a fonte nao deveria alcancar (mais visivel na borda da contencao). O unico
    // termo ambiente da cena e a luz ambiente global (ambienteGlobal). Assim a
    // luz pontual so afeta a superficie via difusa/especular, que dependem da
    // orientacao e zeram nas faces opostas a luz.
    vec3 diffuse  = light.diffuse  * diff * texColor * matKd;
    vec3 specular = light.specular * spec * matKs;
    diffuse  *= attenuation;
    specular *= attenuation;
    return (diffuse + specular);
}

void main(){
    // cor base: textura ou cor solida (objetos sem textura, como a lanterna)
    vec4 texel;
    if (useSolidColor)
        texel = vec4(solidColor, solidAlpha);
    else
        texel = texture(imagem, out_texture);

    // descarta fragmentos quase transparentes (folhas, chama, etc.)
    if (texel.a < 0.1)
        discard;

    if (!useLighting) {
        FragColor = texel;
        return;
    }

    vec3 texColor = texel.rgb;
    vec3 norm = normalize(out_normal);
    vec3 viewDir = normalize(viewPos - out_fragPos);

    // luz ambiente global (constante em toda a cena, sem atenuacao/contencao).
    // Tambem e modulada pela reflexao difusa propria do material (matKd).
    vec3 result = ambienteGlobal * texColor * matKd;

    // contribuicao da fogueira (luz pontual), contida ao volume do terreo
    vec3 pointContrib = CalcPointLight(pointLight, norm, out_fragPos, viewDir, texColor);
    if (pointLightConfined)
        pointContrib *= fatorDentroDoVolume(out_fragPos, roomMin, roomMax);
    result += pointContrib;

    // contribuicao da lanterna (luz pontual branca), contida ao seu proprio
    // volume (ex.: o segundo andar)
    vec3 point2Contrib = CalcPointLight(pointLight2, norm, out_fragPos, viewDir, texColor);
    if (pointLight2Confined)
        point2Contrib *= fatorDentroDoVolume(out_fragPos, room2Min, room2Max);
    result += point2Contrib;

    // contribuicao do LED vermelho da tornozeleira (luz pontual externa). Nao
    // deve iluminar o interior da casa: e anulada dentro do volume da casa
    // (inverso da contencao das outras luzes).
    vec3 point3Contrib = CalcPointLight(pointLight3, norm, out_fragPos, viewDir, texColor);
    if (pointLight3Excluded)
        point3Contrib *= 1.0 - fatorDentroDoVolume(out_fragPos, casaMin, casaMax);
    result += point3Contrib;

    FragColor = vec4(result, texel.a);
}
