# Plano da avaliação final-v2

Escrito antes de qualquer execução. Sistema avaliado: tag `v2-frozen` (`f054f50`). Código, prompt, corte e modelo não mudam.

## Pergunta

O sistema completo (modo C: descrição + incidentes + diagnósticos) acerta mais casos do que o modo B (descrição + incidentes)?

## Casos

40 casos em `data/eval/final-v2.json`:

| Grupo | Casos | Resposta certa |
|---|---|---|
| `standard_known` | 10 | a causa |
| `no_similar_incident_known` | 10 | a causa |
| `misleading_similar_incident` | 8 | a causa |
| `standard_unknown` | 6 | "não sei" |
| `unknown_with_unrelated_anomaly` | 6 | "não sei" |

**A mistura de grupos foi escolhida e não representa a frequência real de incidentes.** O total de acertos vale para esta mistura; não é uma previsão de desempenho em produção.

## Resultado principal

- **Unidade:** o caso, não a execução. Cada caso roda 3 vezes em cada modo.
- **Acerto do caso:** pelo menos 2 das 3 execuções certas.
- **Execução certa, com causa conhecida:** a primeira causa da lista é a esperada. Acertar em segundo ou terceiro não conta.
- **Execução certa, com resposta "não sei":** o status final é `InsufficientEvidence`.
- **Comparação:** C contra B nos mesmos 40 casos, com o teste pareado de McNemar exato, bilateral, nível de 5%.
- **Onde ler:** linha `all_cases_api` da comparação pareada que o avaliador já calcula. Ela usa a saída bruta de B e a saída validada de C.

Serão publicados: acertos de B e de C em 40, casos que só B acertou, casos que só C acertou, a diferença e o valor de p.

## Resultado por grupo

A mesma tabela sai para cada um dos 5 grupos, sempre junto do total, inclusive onde C for pior. Os grupos têm de 6 a 10 casos: servem para descrever, não para provar diferença.

## O que conta como erro

- Tempo esgotado, JSON malformado e IA indisponível **contam como erro**, em qualquer modo e grupo. Nos casos "não sei", IA indisponível também é erro.
- Nenhum caso é retirado da conta depois da execução.

**Ponto a decidir na revisão:** o modo C faz duas chamadas ao modelo, uma para escolher os diagnósticos e outra para responder. Se só a primeira falhar, o código usa os diagnósticos ligados aos incidentes parecidos e continua; o avaliador pode contar acerto. Pela regra acima, isso seria erro. Proposta: publicar o número do avaliador e, ao lado, uma recontagem rígida em que essa falha é erro. Ela aparece no campo `Warning` como `Diagnostic planner failed`.

## Resultados secundários

Modo A (só a descrição), acerto entre as três primeiras causas, "não sei" declarado pelo próprio modelo, citações válidas, latência e número de falhas da IA. Nenhum substitui o principal.

## Como interpretar

- C só será chamado de melhor que B se a diferença for positiva e p < 0,05.
- Se p ≥ 0,05, o texto dirá que a prova não mostrou diferença, o que não é o mesmo que provar igualdade.
- Com 40 casos, só diferenças grandes aparecem: se todos os casos divergentes forem a favor de C, são precisos pelo menos 6.

## Execução

Só depois da revisão do gabarito, nesta ordem:

1. Corrigir casos que a revisão reprovar e rodar o validador de novo. Depois do hash, nada muda.
2. Gravar o SHA-256 em `data/eval/final-v2.sha256` e fazer commit.
3. Com o SQL Server e o Ollama no ar e as senhas do `.env` carregadas como variáveis de ambiente, rodar uma única vez:

   ```powershell
   .dotnet\dotnet run --project src\IncidentCopilot.Evals -- eval final-v2 --reps 3 --min-sim 0.70
   ```

`--min-sim 0.70` é obrigatório: sem ele o avaliador roda sem corte e os grupos perdem o sentido. O valor 0,70 vem do código (`verify-dev-groups`). Confirme que é o corte congelado, assim como o modelo padrão do avaliador, `gemma3:12b`.

O `FinalV2Guard` recusa a execução se o hash não bater ou se `final-v2-run.json` já existir. É proibido usar `--cases`, `--max-cases` ou `--resume-partial`.

**Se a execução parar por falha técnica** (energia, Docker, verificação de isolamento) antes de gravar o resultado: guardar o arquivo parcial, registrar o motivo e repetir os 40 casos do zero. O relatório contará todas as tentativas. Resultado ruim não é falha técnica.

## Publicação

**O resultado será publicado seja qual for**, com C melhor, igual ou pior, e com os 40 casos e as execuções completas.

## Limites conhecidos

- O autor dos casos é um modelo de linguagem, sem participação no sistema. Ele não leu os textos de dev e final, os prompts nem os resultados. Leu os 60 incidentes, os cenários, os diagnósticos e o código de busca e de avaliação, e viu quantos casos dev há por grupo e cenário.
- 7 descrições foram reescritas durante a criação, por causa da busca, das regras de texto ou da sutileza dos casos. Nenhuma passou pelo modelo de linguagem avaliado.
- Os grupos com e sem incidente parecido foram definidos pela própria busca do sistema, com corte de 0,70. Alguns casos ficam perto dele: FV2-33 (0,702) e FV2-16 (0,686).
- Em 3 dos 6 `standard_unknown` e nos 6 `unknown_with_unrelated_anomaly` a busca não traz incidente acima do corte. B tende a acertar esses casos com facilidade.
- Nos `misleading_similar_incident`, o primeiro incidente tem a causa errada, mas em 7 dos 8 casos a causa certa também aparece entre os cinco primeiros.
- Só entram as 8 causas que os diagnósticos cobrem. Falha externa, configuração e outras não são testadas como resposta certa.
- O cenário `job-failure` traz no banco um texto de injeção de prompt. Ele atinge FV2-06, FV2-16, FV2-25 e FV2-38, só no modo C.
- As 3 repetições usam temperatura 0 e a mesma semente. Medem estabilidade, não são amostras independentes.
- B é medido pela saída bruta: uma causa certa conta mesmo se B também disser "não sei". C é medido depois da validação. A diferença pode favorecer B.

## Validação dos casos

`scripts/validate-final-v2.cs` não chama o modelo de linguagem e não mostra os textos:

```powershell
.dotnet\dotnet run scripts\validate-final-v2.cs
```

```powershell
.dotnet\dotnet run scripts\validate-final-v2.cs -- --scenarios
```

O primeiro confere formato, tamanho dos grupos, termos proibidos, frases de 5 palavras copiadas dos incidentes, de dev e de final, e o grupo de cada caso pela busca. O segundo liga cada cenário e confirma que só o diagnóstico esperado acusa.
