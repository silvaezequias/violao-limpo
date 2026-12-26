# Violão Limpo

Programa para Windows que tira o chiado do violão (ou de qualquer microfone), deixa você se ouvir em tempo real e grava cada entrada em sua própria faixa. Não precisa de ASIO nem de driver.

![Tela principal](docs/tela.png)

## O que faz

- **Tira o chiado** aprendendo o ruído da sua entrada em 2 segundos, quase sem somar atraso.
- **Você se ouve ao vivo**, com cerca de 10 ms de atraso estimado nos aparelhos testados (buffer a partir de 128 amostras, conforme o que a placa aceitar).
- **Som nos dois lados**, mesmo quando o cabo manda sinal só em um.
- **Várias entradas ao mesmo tempo:** violão, microfone do fone e outras.
- **Filtro de vazamento:** reduz o som do violão que entra no microfone, e vice-versa.
- **Timeline:** grava em faixas separadas, grava por cima, corta, move, desfaz, importa e exporta WAV.
- **Timbre:** graves, médios, agudos, compressor, abertura estéreo e reverb.
- **Afinador** com seis afinações, que acha a corda sozinho e diz se é para apertar ou afrouxar.
- **Libera a placa de som** quando você vai para outro programa.
- **Canais para outros programas:** cada entrada pode virar um microfone separado, com o nome que você escolher, no Discord, OBS e outros. Cada canal usa um cabo do [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) (opcional; os pacotes A+B e C+D somam mais quatro) ou do [Virtual Audio Cable Lite](https://vac.muzychenko.net/en/download.htm) (mais um, grátis para uso pessoal).

## Como usar

1. Baixe o `ViolaoLimpo.exe` em [Releases](../../releases/latest) e coloque numa pasta sua. Os ajustes ficam salvos ao lado dele.
2. Abra e clique no desenho do violão para escolher a entrada.
3. Abafe as cordas por uns 4 segundos para ele aprender o chiado.
4. Toque.

O arquivo não é assinado, então o Windows pode mostrar um aviso na primeira vez.

Para o microfone não gravar o violão: abra o cartão do microfone, ligue **Não captar o som de: Violão** e toque só o violão por 5 segundos, sem falar. Cantando e tocando ao mesmo tempo, pode sobrar um pouco.

![Configurações de uma entrada](docs/configuracoes.png)

![Afinador](docs/afinador.png)

![Um canal por entrada](docs/canais.png)

| Tecla | Ação |
| --- | --- |
| R | Gravar / parar |
| Espaço | Tocar / parar |
| S | Cortar no cursor |
| Delete | Excluir trecho |
| Ctrl+Z | Desfazer |
| Ctrl + rodinha | Zoom |

As gravações ficam em `Músicas\Violão Limpo`.

## Compilar

Rode `compilar.bat`. Ele usa o compilador C# que já vem no Windows (.NET Framework 4), sem instalar nada.

## Testes

- `tests/testar.sh`: filtros. Precisa de `tests/ruido_raw0.f32` e `ruido_raw1.f32`, gravações da sua própria entrada que o `tests/Probe.cs` gera. Elas não estão no repositório.
- `tests/afinador.sh`: precisão do afinador.
- `tests/motor.sh`: gravação e alinhamento das faixas. Precisa do VB-Audio Virtual Cable e de uma entrada cujo nome comece com "Viol".
