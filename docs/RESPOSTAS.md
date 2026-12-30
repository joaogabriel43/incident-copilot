# Respostas das Perguntas de Entrevista

Gabarito das 15 perguntas de estudo para entrevista (perguntas mantidas fora do repositório público).

1. **Por que não deixar o LLM escrever SQL mesmo com login somente leitura?**
   Mesmo um `SELECT` pode esgotar CPU/memória/tempdb (cross join, full scan, sort gigante), ler colunas/tabelas fora do escopo do diagnóstico e gerar consultas não parametrizadas que poluem o plan cache e dificultam auditoria. Com catálogo fechado, cada query é revisada, parametrizada, escaneada estaticamente e tem plano previsível.
2. **Dois bancos vs dois schemas no mesmo banco:**
   Dois bancos permitem logins e papéis totalmente isolados (`copilot_app` nem mapeia usuário em `ShopDb`, `diag_reader` nem vê `CopilotDb`), além de permitir resetar/re-seedar `ShopDb` sem risco de apagar histórico de incidentes ou auditoria.
3. **Risco de `VIEW SERVER PERFORMANCE STATE`:**
   Em SQL Server, permissões de estado de servidor expõem metadados e texto de queries de *outras sessões* nas DMVs. Em uma sandbox fictícia isso é aceitável; em produção compartilhada exige revisão de segurança (possível exposição de dados literais em queries).
4. **Por que `Microsoft.Extensions.AI`?**
   Desacopla o `Core` do provedor (permite testes offline com `FakeChatClient`, avaliação local com `OllamaSharp` e provedor pago opcional via configuração) e viabiliza middleware padronizado via `DelegatingChatClient` (`BudgetGuardChatClient` e OpenTelemetry).
5. **Quando usar tool calling / agentes?**
   Apenas se a avaliação demonstrar que investigações exigem múltiplas rodadas adaptativas (uma consulta decide a próxima). Aqui o fluxo é linear e previsível; limitar a 2 chamadas reduz custo, latência e superfície de ataque.
6. **`commandTimeout` vs `SET LOCK_TIMEOUT`:**
   `commandTimeout` limita o tempo total da execução do comando no cliente (cancelamento TDS); `SET LOCK_TIMEOUT 2000` faz o SQL Server abortar rapidamente (erro 1222) se o comando ficar bloqueado esperando um lock — útil para falhar rápido sem travar esperando.
7. **Auditoria antes e depois:**
   Se o processo cair, sofrer timeout ou OOM durante a query, o registro inicial ("started") continua lá para rastrear o que foi disparado; o update final adiciona duração, linhas retornadas, truncamento e status.
8. **Provar permissão restrita em teste:**
   Usar Testcontainers com o SQL Server real, conectar com `diag_reader` e tentar `INSERT`, `UPDATE`, `DELETE`, `CREATE TABLE` e `EXECUTE`, esperando exceção de permissão (ex.: erro 229/262) — nunca mockar o banco.
9. **Papel do RRF:**
   Scores de BM25 e distância de cosseno têm escalas e distribuições incompatíveis. O RRF usa apenas a posição (rank) em cada lista (`1 / (k + rank)`), combinando relevância lexical e semântica sem calibrar pesos mágicos.
10. **Teste de shingles:**
    Detecta cópia literal ou vazamento de frases entre a base de incidentes e as perguntas de benchmark/avaliação, garantindo que a nota mede generalização e não memorização lexical.
11. **Prompt injection na descrição ou no banco:**
    Todo conteúdo não confiável vai codificado em JSON dentro de blocos `<untrusted_data>` na mensagem do usuário (nunca no system prompt). As garantias reais estão no código: lista fechada de diagnósticos, validação de parâmetros, `diag_reader` somente leitura e `CitationValidator`. Na pior hipótese o modelo distorce o texto de uma hipótese citando evidências reais, mas nunca executa SQL arbitrário nem inventa citações.
12. **O que o `CitationValidator` resolve e o que não resolve:**
    Impede citar IDs inexistentes ou de fora da análise atual e descarta hipóteses sem evidência válida. Ele *não* garante que a interpretação lógica do modelo a partir de uma citação real esteja correta (ex.: citar `DIAG-BLOCKING` real mas tirar conclusão errada).
13. **Congelar conjunto final com SHA-256:**
    Evita overfitting e viés de confirmação: os prompts são ajustados apenas no conjunto `dev`, e o `final` é medido uma única vez ao final, com o hash provando que não foi alterado.
14. **Contagem absoluta + Wilson 95%:**
    Com amostra pequena (`n = 15`), uma diferença de 1 caso altera ~6,7%. O intervalo de Wilson mostra a incerteza estatística real (mesmo próximo de 0% ou 100%, onde a aproximação normal falha).
15. **OpenTelemetry sem vazar texto do incidente:**
    Criar spans apenas com metadados operacionais (nome da etapa, quantidade de resultados, status, duração, contagem de tokens) e manter a captura de conteúdo sensível desabilitada no `UseOpenTelemetry` do `Microsoft.Extensions.AI`. Um teste com exporter em memória valida que nenhuma tag contém o texto do incidente.
