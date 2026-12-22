"""Silhouette Studio 5.0.414 PNG, JPEG and WebP sticker sheets on US Letter or 12 x 12 inch media.

Usage:
    python studio3.py sticker.png sheet.studio3 [--legacy-blue-inner] [--overall 2.5 | --size 2.6]
                      [--inner-in 0.030] [--outer-in 0.025] [--border none|background|shadow|shadow_border]
    python studio3.py layout.json result.studio3 [--preset dual|38-8-1|16-8-1] [--preview preview.png]
    python studio3.py result.studio3
    python studio3.py --help

Example input: {"units":"in","objects":[{"type":"circle","x":1,"y":1,"width":2}]}
The template, SVG path parser, preview writer and Windows font helper are embedded.
Registration defaults to the four-corner Base marks. The sheet cut and print-only dot default to on.
Image sheets default to red inner and sheet cuts (38-8-1) and blue outer cuts (16-8-1).
Use --legacy-blue-inner for the original blue inner and red outer layout.
Check both active materials in Send before cutting.
This is a narrow template-based writer. It is not a general-purpose project editor.
"""
import base64
import hashlib
import math
from pathlib import Path
import struct as st
import uuid
import zlib
import re
from contextlib import contextmanager
from contextvars import ContextVar
from functools import wraps

if __name__ == '__main__':
    # The portable runtime isolates the search path even for direct CLI use.
    import sys
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    sys.modules.setdefault('studio3',sys.modules[__name__])
import preview_cache
try:
    import rust_contour
    import rust_contact
    import rust_fit
    import rust_level
except ImportError:
    # Keep the standalone Studio3 toolkit usable without the desktop bundle.
    rust_contour = rust_contact = rust_fit = rust_level = None

BLANK = zlib.decompress(base64.b64decode(
    b'eNrtfQl8XFXZ90wBgUJF8GMRgYZFFonlnLvfWtqmaZMmNhNI2ywjEs52M5PMRjLTLEqpvlTg9fdZECvdoFVAFBFcXxeW'
    b'IugrCIgLH1h2fii+CnwFQUGgyfece2dNUzK8pr6f6TnJnXvPuWd7nvN/tjv33hmIJ2LpnMhmBTI/GgqFHvleyE+HB7vQ'
    b'Dw4J9tu+GuwvCwf7Xfnzv83v9x+3X3hQsH/t0Mp9IY3Pq6SSSnsvXes9eLx/cN2zh5fvB8rlP3zsN0Kh8Dwo1vX766Qo'
    b'B9L+HlnxwhzpF3CwoLStWTA+H545Ixgv/MLY7Dq5PZPfwvnemg+dUZdvsdDzNtTLLejJ723CFG6EjwNgw9oQ1jzvK9Dq'
    b'ZmhVAz1tqwsFPdfUbds6e8FXvnziguuvO7miu2LL8MHFHg8uEheSMy7MtrDJ8vfCxtKpgSxJZecG7a+XrfYvNCqRcu+i'
    b'UFknPd5V9XKT4yYFj5MjQ3mWyu3BBy6t37TRqa8oLGxHhiaYzLiaq+p1fXZ9eA+sKh0d5+++XF86mb0b2HR3WeXwkRP2'
    b'cWK+o6CzGiBu26JZ5TUkC0gumw7P9HsZgxQuLWKwhZsqOq1c3fAp8HHBDSsX7DfByXufue3uG+qPvmdGcT4FqsKXwoe0'
    b'SOf0x1PZmnNIRvQfCNnTl8V7YtkzDiuc8U/4ZbVQtBxWkJN+XpOQJR8ZFHJXk5EVRX9Nur+GpTPDNRnZZk6eh5Iuufkf'
    b'hPfmAAU0IR584IGzKxgtB+fCI7lEVtZcmcrGswnBP6LJBfvYwiJJASk1deEKfqzZnt8WBjDathCYKXkreI/wBynrv/y4'
    b'wP/iOly+LhQyZYNr5EjhF2GcU27xl5DkF7KcxaXj8BnwIdeA5bJyV5/LyvpI1tm08QP+lq8vh+9P51Jc8HDZcQX2DpLI'
    b'KJPl8PiRd19sP19drQmQKr0MiT6JzsUBb2qWkWHR/6X1R/p64Kavn1FUVIdedd+C37Z8YYKOxoFz/Ek5QjELCmvR+Bba'
    b'ZOo3PD4TnriOLl2vz1zbWgN7W9M4sj0XMSqIbjoGN5Gpc0QocQxs4pB7+hfrw++SdZXHMyqYGL4HHRHMpNw5k2vts7QG'
    b'yxnKmTlCeDYmtuBIMwTWNIywg3TD1DRqGK5VPng57xQ6pw86XY4dU1DDEbpNDSFsjlxDFxrSTVc3CJsidIZL6Ly3SnSa'
    b'FLncZJZuCZ1gjXLDczmngE6Xmq6p0KnQyUKXo8uHpxSdD74zOlEoj06iI49apkMpZlhwrluW7THTMjTH4aDhFTqnPzqF'
    b'pmuuSXWXC2zbrmuDleeUEK4xR8fUnXrd+ZtqdadAtkaESQyuuwiblmd6HmcaN4RtUq7QqdDpTr3ufLRK3SlsxG3TAefT'
    b'ZNTQbIJglgYDzY6QIThR6Jz+6DQNTG0KNt3GrkssTegOppbwdM/RTGTQqdedT1SpO4nteI5hM+Fy3TY98D8JMl2LmsRy'
    b'bYd6Cp0KnVOvO5+tUndiwzNM06PUdZiGOUPc1YkFHieE7DbThELn9EcnwJLYNtY0DTlgzV1scqLZ3HYp5hTp3tTrzuer'
    b'1J06Mh3X1AwT7LmGBII9tpCFOLKFzm2q0KnQOfW684UqdadmAARtw3KZwwmzTMtyLYxd6hLkYY8qv3MfQKeu64wYxETI'
    b'EroHXp4N8RFzKAF3jwmKpl53vlzt1XhiM4c4jhCYOQaIikltDyGNcGph01SWXaETTb3u/GuVupM7lqmbwvE0HdCouxZE'
    b'RogKKDURcWwVFe0Llp04Otd002CUIYeC9fQ0xgyXYBPrWOyF651vVqs7baTZrkCgP03DpojbGkiNYzLBYZJEV+hU6Jx6'
    b'3TlWpe60LaZ5GgFwEhsj6mGLGQYERhqE8rpwuELn9EenxQ0D6za3XOxoFsMcY9BWnsCCaBYn5tTrzv1xdbqTEQJRkOWC'
    b'aSeG6SFGTd2QCtUhlGNP+Z0KnebU686DcZW6k2kIQnbHQcRgrmtQjxieQyA2EgTZWFn2fcGyuxrHTDeobQJQXRP+NXkz'
    b'HVhSZIKPN/W6871V6k6bIdN1IUgHPDLP0zVbOAzidwyeiOu4yrIrdIqp153vr1J3CoNgjD3CNU+3YGLcwZqJmcEQtV3H'
    b'Udc79wF0AgIoM4ktmCeoYxlEWLqNDd0jxODEM6Zedx5Tpe7UXYdBZOZg7ArNcRwTQWBkaURzTd30bOV3KnQaU687j69S'
    b'd+oeBaWpIQ6K3cQUfFBP59TxTIEMjlx1vXMfQKdHNV1oNscIGR4VtmUSAZEyk7f52sjBU687T6pSdyLs2MJm2NURY9hB'
    b'1DURRTJqp9jSNFuhU6Fz6nXnaVXqTvAxhccwdwzH5JQZpsFM+IQISWDLENoe0TnDf1b1bhh2xm98Lqz9F0Bn+LlPHT5f'
    b'Hj5z/8n+A6f3dx8+v/vTH6qrqKQQHP5z4eBZ+SEf/wzLZ5ff/MtxdWf9+Oo6v4lfcseLV9axD66vC9ZAlnzi8S/VvfzT'
    b'kwKW+iVvHbqu3hk5qazO6uPX1f/+lCvL6lzwwavq25+7oqzO6ydeVU9f/Xx9qST0/nX1Y/uvKyuZ8frn69effFVZyUtL'
    b'1tUd/v6r6ks9ryXr6h7X1pWVNF/9wbr/COf7GRu72OfeXSO/nj82tv1rb0J+26zr5pezPNlzTP2fLzumft6S99Y/1rPy'
    b'Zr/+Ye+tD57luzxf79MFVj20+uQ62rAJaLlRW1/3pRslvxpP3FTX9eRpcNRVt67+y1+QR0+cu67+mG9fBUd3tl5V/+9p'
    b'ebSy/ar6k46Tczu/cV399o/IowvOXFe/cpmk6dHPfaHu1x+VR+kbv1C3+ePy7OyTT6pb9WF5FK7dk9Cfk04M96RTBaEn'
    b'WOgYGeAxCdNFmrRQzHIgNNZNGxE0ocPkP5rdL0hWdGeC3pSBmkYXRkxqE6x5hoEtTrCtccId1yO27WHqanvhK48FVbpP'
    b'jiF0Hes2uE3U0AzNw1wgqiPTcHTMPEe5TwqdU+8+La7SfdIo91yX6cIxkWGboDu5yQ3Hs5CjeZapnPt9AJ3gQnPHdmwK'
    b'3rynIwjqHIINzzNNzSQM8anXnU1V6k6uI9e2Lcx1alsWIphoAFXXcQyTC6xrCp0KnVOvOyNV6k6se56tc9swNe5AIIwE'
    b'87jFbdMTmmbyPaNTSIyFTRg2vN7nwtJ3ROceQRd+5unuBXd8C519+w9/eHZlCwXCfyR63FQ4uFJ++Ksl32903ve/X/fY'
    b'Ye3BG3nO+cmf7ywczJfclTW+cNitdamPs7pwlyyU7eDgzgL/ZY1741+r6GN+sbPyPhp+urSu2LTYGdR4OB/tXf/WMT+R'
    b'e5m/PvnKwnIWLT55Sd1idmPdcT9aUeSMPA6iveF8yYUF0h5JtfnVw58//ebv1Eiq4ECDg/myo0MPvgXmWqAmlJ/Sdx61'
    b'i238qsXGss3IHdvqilVLjZfvSa6WJBLxzIAoyJWre8zAyDMsohvMtG0qHMYsXadCaBYVk0R3IuhN2YDpYwO46xq2ZiLH'
    b'skxELc50TYBR0DSLEcbxXniA9/xqoztkGRa1GfM08Euo4MhByEMap5Q7Blf+s0LnXniAl1XpoVBOPK6DzjQ1S2BkMiyf'
    b'SuMG+CeYeDZT6Jz+6LQE0YXh2Nx0TFh+wQQ3IcCnJkPIMB1t6nVnrNqbgRkxkMkRteVzaJYAU88I0pkr39nBsbqhTaFT'
    b'm3rdmcTVPoTGkcdczSOWo2NhCcGxiZiOiENAfxoKndMfnZrmcYdgCnA0MaOYM415pu5AGOJSODf1urO/St3pCWQhikFz'
    b'uoYQBnVNl1ueq1NXNyml6lsFhc69cGVssNqbMgjDVPcI5py5zLYsg8s7L7HJDGLqRN3Qtg+gU9imwxj2DOLpmNg6EjbX'
    b'ue45nCDD43vB7/xUlbrTcrlpcgu7pm1rOkXENQmnNtEsXeiuevmBQiffC37np6vUnZ78QhbmoQsi702mjGmOqevYcjX5'
    b'qKT6zmsfQKdncNOTrw3SHdPzBPEwtTTbsx0Gnh5gdep152ervpvF1iDZWAfvw7aQAKwayBAGM/xnexU6FTqnXnd+rtq7'
    b'WTRbeJZtCwM0qG1oDqOMIg2iIw9zcEMVOqc/OrFhaBYXumUQRE0kHAAmMcGoMvkyd2pPve68okrdKXSd2hCjO4xz+fS7'
    b'Z9ieRsAbBR3qQiSv0KnQOfW6c3213xW5ri4cqjOMsKFxcDwNalqMO1zDwsPK79wH0OmAcgJ7aXLMPWJYVBiaIe9fRswR'
    b'kCFTrzs3Vak7DYubjo0N5BLTQDa3hYM5dpBFbAjdsXrZq0InmXrdubVav9PTbdNlAEUZqxtMM7glf0IIYQu8Y24qdO4D'
    b'd4F4BPjLsGtTRze5qyEN/nWMXWTbBO2FFxZeX+1d1A7EQhaWb8pmAsGnpjNHfu1uMkcjrrLsCp174YWFX69SdxJhYmYy'
    b'TjCnBvVszAV1iWW5glm20p37RlRk6dzWEcIONwkTYDxNhAlyXMotsPl74f7OW6p9+YEnMCbgYTIP6waS7yHWmW0hhwnd'
    b'NGyFToXOvXB/53er1p1MOMgxNQMRg7jCxdSyoUxYwrSwp+5R2gfQabnMdHUCuknouhCOZrvUMaitITChjrcXfmTgh1Xq'
    b'Tte2DAPcDfmeLUSp7pke1f2Xw1lcmJ66N16hcy/8yMDfzSq/Z7c0nRNGLZPbFhGWRZmg8o3e4Ik6VF1R2hfQSQz59hD5'
    b'82agpqihcWoS7DFONYAAsfbCD1KPmlV+V+QKTQNgGowaJieOoXPGLBcbYO9dMO8KnQqdU687W+dWe288cj3NcYknH82W'
    b'P7WFNM3lliN/LNB2lGXfB9CpCc/RqOmCc8eRvJLoIVMzXcfDyHBNdy/E7CvmVnlvvGcy28PYdhhzuKCcCyJ/LJBw7Bi2'
    b'eq5IodPdCzF7eH6V98ZrlsUNwVybmI7FdAoeMTU9JBwI2anlKnROf3RSnUhj7jFkegLrzGC6YWEun5PwDLo3dOd75lfp'
    b'd3pI1zwDYWZ6ELnZJsWeME1Ttx3NdV31XJFC517QnZ9cVO337K6HEBbIklMydXmREzS6Bo6oRuWVWIXOaY9OG+JiZHsu'
    b'kr97oZuOwU1k6hwRClEyNqfqVcQlJobXVIlOZpuWjh3QmpQyyrDFhEaQfHuVBcZd37PfeZq/k0BLe/6zcUcGJ2rqKrbw'
    b'STCB98gTB8MmJ5OQE+heyFLp1NwTw8HJICfno3sUI5gStW3PIYYjbBMx1yWm7dnEdVAZJVyIDGC9uyBnyLa5rjueJS9B'
    b'6Mgxscdt8KWxAwGeh6vpXb5emeSy6bwYyZEGsjkeTxtzdDGUFamBeDqFu3lPbDjXm6KrvPBeHr2cYVBUxjCZq6bT8D7M'
    b'MMHLGQa56hgW3lcZlhH9ZQyTOYWwSRjGKximEDapDtPmnlqmw7S5s+XA75jka+fCeX6l0t3ZdDpBq5xxFZ0XJix7z6X6'
    b'UunBVHhylu39CVQqsgquiSq5Ft63uZbxyrkmcwprVXCtAmsZhbVquDYoQPV/pMA1P1cd1mSaKbvnvbmBLKEJPwrzA1r/'
    b'DkNds+TvizIP5ivfl+JgZnjyRbJuFf1Xdly9PfhnTCFc8jHCFx0QMO4o2PbPO/j+aZJI1Mw9vizE2i02PA4KZuRPyvVY'
    b'mIinxNyGBgTp1Hx8UlirhV48kZi7uAEtwrbffSrtxeeOwIgwfuhY2GSLhQO5fm8umiSVak4W2pVquhziLEHBZuo2NYSw'
    b'OXLlA1RIN13dIKxUU2i65ppUd4Hltu26YGtdTgnhGnN0WIRSTdPAFCI3Q9gYjLClCd3B1BKe7jmaiQxaqglViG1jWBTk'
    b'QD8uNjnRbG67VH4VpnulmrquM2IQEyFL6J7NhA3zYA4lwuVM0DLaJ/tF8VLNyX4/t6zPSX4tslRzst9GK9Wc7JeAykaf'
    b'5KX3ZZyf5BXPpZqTvWqxjEuTvFisVHOy1+iUYWmSl0aUcWmSR6RLNSd7ILBUc7LHX8q4NMnN3mWjT3JrYxk/J7mRpwxL'
    b'k3xtXcb5Sb6kKdWc7JLkSF7NzQyVR1wlb6UUVJRscSn2L3nQpfC25B+WLqqULJJ/lEmx2NxD87Y6eLecryPvAS36ofLL'
    b'jF+78bQF9/+ieUHFRcBQaIG6zPj/0WXGU/IW87iK4qWL5Daj0O6L+Urh8woG8X9NQE5Z4ZrioucL11SgoKywbCpzCgcf'
    b'mpBX47oIHzkxzYXLlffWgUPpr9X+ZaQX9xO2nrfE/92qUM3Jwe9g3XXY5+u3+b/5VJpIquxHpQqlpR+VKj1DN9HV00IK'
    b'XCNN55YDog9WDzFEDWqBYtNtQm1LaHt+WdjRocDdmFkgJ6ApvH/BJ4KdvJZ7VDioN8DS/WIkVJaRDfxQ3CIW9sCeGlg4'
    b'VDNth7o2tk3QdBpYJFc/89JVFVeIx+dDeeCkPW9AZLOif47f/5zAp02RpJiDdxtZkyM74ImYhmERzRUu4q7BBFgKKn9d'
    b'0bMEFzMfPfnsS4/aMb+w5OPzVYysbdq4cf6MvHdXgHLoQ/ApFykrkpkEyYo1ocp8kTdgmT1wjQxmSLaA8bWYLVyqI4qY'
    b'B7q6Gt7MrphhYYgK9kw0/pRxaPLxfSaFxzNpd9Cet+4rC8IH+OcOCSC/oCjH4YJkbfPjkfAbY0EqHci45o+gN56BAMi/'
    b'kcp0PKKBIdVNQmxw53TueOCQYH8zjHAwi3dxNT8UCqxGQPMkIUVVUV248vpaWWBaTev/BrUBBeFwmEPb8AH5mCT8wtjs'
    b'Ork9k98Kirz50BlSLy3wwxJvQ73cxlna3bVjY14YsTYELqr3FWh1c33wTcu2uvwq1tRt2zp7wVe+fKJvy8q7K7YMH1zs'
    b'8eCSUpUzLsy2sBW+tpHB71z5Eb6+oKv8+iUq7l0UKmvf411VLzc5ZFLwOPH1ta7fXye3Bx+4tH7TRqe+orCwHRmaYB7j'
    b'aq6q1/XZ9eHJ7GY4sIpfri+dzN4NHLq7rPIe7NCJFTa3BojbtmhWeY3CJYGwr8fDvpyMN3ThpnfyGE7JF+73Dv5KIbKd'
    b'WFLflB/nF2dargNmlDNCrs29dflaM8tqBLCR8ClY5crhYZyBPTgh4Ymt+2TuWBU/FhoOn1QxFszc3wrzC8Tt+zD/b9w6'
    b'YipJU5L27iVt90pFSTuqQj4kw7ctDA4PKrOzflX53rgXj9gyY0bBa5Tmou6izXmr9vKCPcYeE15/i/XG045u6OH9/3v2'
    b'tmiBILOXv9H5n7m4m+lPZ2O9yZjHwwf9Yyy6L7/I//JsCr+vLMaQ6fJzIo2zZh4rZWVW09LFbQXIHiRDi9eGHvZtxkBb'
    b'46LQLb887k9SvHrqWkCzfHvdIW8TqUQOziztAqV/yBFyC//mydVvw8GypsV1K4bOf+nJBZdtETPueja9bEbHKfc39//s'
    b'M/R7O6zTV50U/tDaztpNv/jwDeu/euQt37qz7Tdb11uXXn9lX+0jJ13RsHRz6id3fXjowr8c6B6RS/VsOeUbP73iwdSq'
    b'xtUP7XfP7U9/tPajj7/49p3ppzYOGjsgKj7joQd2hte8D6irg6l/BgjfHxTjQTCf94Eg1ywFNX4FSG9NVRWuu+9Lf39j'
    b'YUvq6RMOu/qsWx86LLxmwauvPnTPy4/13djYuG7OQz2rEhfOeOYbt8755ei2o7vnuVtnhE7w5p1w2NOrb8NzP/m3Jz7l'
    b'/fyoM0PXXjz6+1jurw9/amZo6LL7nn/+PzN/+s2bqRkXXPhIaFmfF//T5WeJUGjdQyctDB0U3RJ649lLX8m8uOHMUOhb'
    b'h50XDq3Z9rOD1zz44Cup+b+EEHV+B0wxduKMC/72oYVnnvnL0fAzFy579IGWR3/50t30vPAPc33ztjigEi/YWtsQeuJ2'
    b'94QvXQ2L8uL7+/KE/WrRiwegvz+/ececNdd1nO+evTkUGn048crbR3efd9zqN+M9h4R3PnX8Z/WeSOvrT+74bWjDeXeM'
    b'iL+tHj3bTs07pnv76MuvPP/80A8Heo6Z/8YzT8TEzyJrQi8f4x3+reWP3pJclr7Ofvq8xx8PvfFf1627dPCp4cxR2y8a'
    b'2PrSc8nuv79w/8WhCy5+IPLwjY8flD7grmu/Gd6w/t5Dzqpdd/5Ff33t5ScGTht7/b7TXhi8c/TNX7z27R03fPab333r'
    b'rR988+hdn/zBjsP2C73156/Xzrj91T9c/cLYrtcv/uVFg6Oz+7afd+e8zwGdF85bHxp6/t4rn/3VrdtTb7909W0dp/58'
    b'3UfvP3DNAa+umPHMy7ftvGXXru6jrc+PvfrcmY1Prf5kcv6sUO1lNx4R+u3rfzts++tP/eie2auHVs8/IFR7BRSG7qLv'
    b'f7c4+fcbbvgDmXdC66X/ONpUhelY4aVPhJ74sXlCZEvntbPDoUMeOFLxRVVQFVSFfbOCdKmGOk7dvPmD9/Rs/cRx51+8'
    b'6+Fvfe9787aesNqev+rF0aHsa//1b8OhCxpP7bj1/A+knjruocMuffY///eBzy348epdP/j5nWOr5918y7XHXeN+9z96'
    b'wig3dl/i4iNeX/2nh/8Grkn6ufXr//DsDVd7rd6qQ0PzfrMz8uOdO1bfvavx8RM++M2bt2x5cqcIzbv8PuOo+WNv//bX'
    b'b+3curU1HFqHDlnzsasfaex56NrNrS/97ie3hp1sbH4odML9r/W+9Ze/3PJU8w8Oet+ENN3V/eBLjz/37I6ei8Bd/t0H'
    b'yqh/+/+8/cZzQ7/7w1dHDtx+9F3ZE+9Ze8jW96Zvf+WC+v2cg9Y9tnS/WNdrYwe+8MIL99x/1tZjv3nL/Ff6/vjpA+96'
    b'OLH83/oetZ6/NINO+P76U3/1nYtef2zJXx/5eN9tO6IXnwh9/671npcvvuk048Wf3lz3Mem2Ny2JLL5l0QWfGVNJJZVU'
    b'UkkllVRSSSWVVFJJJZVUUkkllVRSSaV3k+4cO39s9TT9O3/s2j1QfcKuH4zuGP3RNP3bMeqM3T4h3WePfnRao/ma0cfG'
    b'nh7bDtv48h/D59PTlu6zRz84ruT40S7AwRtj86Y13fNHndGNoxv81fXpHN0BFJ8PWm26p9Gx+WN3jL5RpHvu2K59x2iN'
    b'HltG9x37DNlPj/5d0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5F'
    b't6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQr'
    b'uhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oVnQruhXdim5Ft6Jb0a3oLqaLFd2KbkX3PkP3'
    b'09P4l6j2RPffx07Yh+zYsYXD0c2jG0Y/AKt+0TSn+cmxJ8bOG/1hWcnqsV1Q0jWtqV696+rRx0c/OXb8BMh/ahrTvWv0'
    b'RxMjf9cXdx05tmBsNmzT5W/2WPfYxfm/t0ejQOX23QkfjY7+bnQEPqfT30j+b9PoRpDud9B30+xva3G9t4+ppJJKKqmk'
    b'kkoqqaSSSiqppJJKKqmkkkoqqaSSSiqptE+nXaFQ6Of57aCjK7dwoQz2p8J2RChI4fy2pyTP7Rf610nvhW15Ns76RH+N'
    b'7nzE+Qj+5409I7/f+ceNN+16YcvGtXJ3xRXyeLN/vGXD2g1bN8mDTWs3+AVb1m4I6vxV1n51y9Yrtq6VHzftfGXTxpsu'
    b'23LTzj9vuPKmnS/Kszt3QvPyvawSnH95w02/37Rx7YYrr7npxUs2w8HaSzas3bLpGuh+68a1m9ZCyZYroECOB9lLNmzd'
    b'DGe2rL3kmrWXQHbLpq2yhX/2kmvl6Wtk4TUbgvyGrVfIsivWbgAy1m6WE9940x82BnP+vT+1Mor/74abpoIBz/3zSSrR'
    b'81wFDQX5cg7Kr+9t2weyOR5Pd7N0isez8XSq1sslEt0pkhS1LJfNiv5uliADA91xXnu6l+5nYk6mXwwM5PrFGbWnD2SE'
    b'4LDPptOJOdnhjCyjCcJFNxeZbAxymQTJQrOkrERSPSKVjZNEt0jmoBxGg2IeHyA0IboHkqQ/2y3HjKd6oDy9SvRDbs5A'
    b'VpZn0vFUtjshUj1+t4WTIsXHn0plY90ZmPEZhfkSxkRC9BfGS5JsQvinB1i6X8wpNgyyfhvIyd6Lp5IklSNAoSQz7XkD'
    b'IlsqLOYT6XSmOz+xQraf8HjOH6svnuwu9O1nZGfdMRHviWWD4caVDOQymXR/dqCbDHiSkSLVncvkT3fj3Uq0/DKUdZAl'
    b'oDyAP6RHlPF1oE9kWax7APqGHMllYfH707DCcgqFGUoy+uOwjsAt0S+XLBsDVZQKGEfFSByAkUxzUVj8IhfSGclq0Q0o'
    b'6fYCdGRyKeYzOBvPZGCleRzQBd1KsgNwAaKy/XEm23MyEMvvujPxLCtmcrm47KwI1O5ULkn9TioRV1p/CWLZdTqxSnA/'
    b'FxQBlAdyNDnQU3YEE4IJyAIGs+9J9w/XegnSM1Arh63NkH5Arj+FWsLk6LNmnt4QT4iaFQD6mqbFZ9Q2gNjURCYQmzn+'
    b'wA2SsbXLpbzUnJ5MngXTWwF8qy2be1CxIDBBblk8JWqWi54kDF/TGmCrdkKJCeovl8JSc46UiEJ1OdwZtUtSfKLiArOC'
    b'1nVlklJzeuMZtXlZCc6Wi0t5SSBlBY1RUWF3uakoLy8ql56ykkCA8sMVZagsX4b54hx2LywXpjyfK+VpokItKNy9swkE'
    b'qzCjomwFBROJV3DmHSQsqFAmZEFBq8+tYN3GS1l++lLQCnOslLU8byrFLSiU0lU6CoSuLC9Bn289TvTy8xyP4EpMRQpi'
    b'lwc0GIEc8A1kpiSEhTWqlMSgtL5CHIMyaHuOL5Gyl0Ae/ROzZtbWcjHQl01nat9l6k+ns7Wo1rE0BxncoIQYtsk514Xl'
    b'GK5hYs22LWbW1sIYlV5ZcUTdqXVqCe/NAT5APGvRHL3WqgWM+xuag/1N/sm8NgfVYlSrIdijfIlZa8rSWlmS7c+JWh3V'
    b'mpCZE1QA44wdOMWFR3KJbGnyciQ8flrjspB6+tO5TK0c07a5rjuexW3L0JFjYo/bDhfY8Sj18ORcePHQwH8Qw83DVHNR'
    b'p96OSce58dZ4kxHpbTJaFrf1RRqbY10rztUjHW190cWRRKS3B7WuOBe3rGjSIyPR3sjypoGmZCRNOob6WLI9N2tmU2/G'
    b'buptGoyM8L6WkRYj2hvti4x0oZaROiOyoiEZXcyMaOPKodbGaLwr2TXk109GMF/almAJt5c2Noww7Gai9U0W9JaEUi2L'
    b'qF4XX1bf3BftjPSyZGKQNyZW0XiT1RSX48s6kWHSuQiRDjfXqSX6mnrT8ab4YJwmG7LR5VAvEUGzZpKOSH+0s6mnZaQn'
    b'21qPhoo12oPx/N5SEdyVxCNRPGFZNtrZNgz9eLI3n1dyXoNdWgOKdvBVLNUHZc0plnQxq5dziw50dfARmM+gX68j4s+x'
    b'ML+uVHuGLm3zezPirclojC6NJGRNpjf3lq3IcMtipkcXt4y0NnZpwEMtsrhlsHXxyqFo8ly9tbEt0bIiluxKNidbYEWA'
    b'b6lFIywZ8Vhjw3C0w0SdmhmjHSuL8+Wd7Zlog5uEeWY7tcgA1cyEnFNLb50e0c4daRmJJSPQc6T33JFZM1sW9+CWDrmO'
    b'sb7oiiVGNNkcj/YukT1lox1tma52F4nORX4PwInhqKQ8FY2xVEu8NTUQjybd4S5tZY4tbU7Mmsn0CGZJfy4jrX7NyGC0'
    b'o91fsyDftopqgzm+NDHor12yoY+k2kd4Y0OcNq6Uo8K+oQ9WrW/WzKhcdblOvXW5lmHZetFAV2dbkurNWdljxF+/thhN'
    b'8gRNwVw7hrxoB8bQQ3ElqBZNytWA3hoTI10dzQPQ9wjtaBjmDW4v72yDmmaqvCbVowkmUVtvynnJeoNUS+RgPwD8TvHG'
    b'HugNKBxcFvBpFU+2D3fp7WgZSEl0gtpldXO8MSZXboQNS7r8suSsmUBRb3S5GevSIgnaCL11tmWoZsiWAZI7GhCUB62S'
    b'bjIaILcX2iWWJYcSwIE8p5pATlvqy89GVwE1AQJW+JIGVJ+bg95yUb0tnUdGzm+TxDGaao/RehOB1hhYBiMB31KRBA9W'
    b'wUdFV4eJuzoGc5JfTGtHFbxrdFexBrfIEb/3uIEL5wAhDYAXwBXvbJHU4WVBryNESwBay+a63Kehn3SA7oOWtMFNRzsS'
    b'KbLUl5nBYE3lGJ26xNSQRxoB91osGDPgAGZLF4Hcto10ag0jUalTUm3DvMPHGeDS9HjnomK7WTM7R5b4yA1aL0rQBEh6'
    b'cdw2r0X20LvSH3uiORVoAdT0gtRr7X2d+qJYVGv35DxBr+WilesHGqutlzQAHvXmPB8N2UMMcLkKZHeYgiaGPZ41E/CU'
    b'DFDi48YoIjXVnIk2tnsSIdHOZl8GAGOZLi2bA406UuRGsjkhkgmph7OAN63N5zK0THZ1tg/wYPUTICMx4KfJGqUMN/d2'
    b'dTb3NaVQhR0IrEAk2dW7ZDCyogt0SFcv6K/eWCyyOJaIjKwc7BrpM7tWrIQyHmtd0TP4TnYAykF7ta+KtLvxrs4I6BBJ'
    b'GcxrpEtvzrClRTnY3UYkyrR4skIH5ro6cELaCmmzAm3M9PY47Yykyi1IqQwn+FLgXYVdWATUtyWimjssfE01BHPr6ujy'
    b'JRYoSElZbKmHXmC1izbL1xs+t0G7D4FuTkh+JWFVRqLLoe7SyDCMgnlHYW4tWlTKJY70RuJgV5OtjUtQa+NKPbJiUW/r'
    b'ikQssoInI9oSs3Wxj6287VgUkysBmPAplf3MmrlSb5OrnmDxOtC9yFi2Ysk724N3GBn02+5j95HOaIZpZZwvrF1Hg8cX'
    b'+6NpgJiRYL0DWV6WWjQsNTmM0NkcjDvS40sJa2xP+L30+vlA46SK2OsDuzHo6xBpS5NDMYly2AZBFoo6tcWnUOp7aYeo'
    b'Lxv+CiHQUilpHUlHw0Cn1p7lHUOx0irlJTDZlgGNpEnb0+4xDYNVa5tYVpOuBtLla06mt/n1WKObAavjlWtSqXuNoXFW'
    b'BLTzxLWLdVNtaX9N9Zaixpf0AN7AsoJf0RvtGILeSlYtr8mzgNCBgpQXdDD4D8D5lZUaPm4MBpJVOJu32/54gX7w51pu'
    b's4ZhfoN565PjwMdleestR5J8ay/p2pLlWBVNRkeinVIjNsOxvxqAOXewUyvy0O99We/K4jnQvXozrHACB3ZxZS6vwX39'
    b'Xz7XgIZshoJfIhHTqcUSpIOnyywUoBf05x6tBkj9IKzGMF8a8UDjJCUNIP04unxirQ9r6uOqJWgNXAXfbbA4boMz7Psi'
    b'wYpMNKcCLYDJSD/IQodEQ0MK/JAJ/Q+gLsEbI4AIWKlUwEfqY7ABA02Az+ZV4Gf5OAW+ldvMFT1FfwS0pPSiJEIAOYkY'
    b'cAKRxkQvAenP42wwkKx2i3S0D4MOXCV9pILsRWMgMaho6SrWtWnI9+WS7iCsJ0gVyA54fzCTRLSjtO6zZvrap8Ps9T2T'
    b'ktVD4M0PUl+aE1J/gN1qKrefvV3aUExSCDpuxNfL+rmBxxX3QId2abEMbWwD3xfsQirrep0YNnS2inlUzKNiHhXzqJhH'
    b'xTwq5lExj4p5VMyjYh4V86iYR8U8KuZRMY+KeVTMo2IeFfOomEfFPCrmUTGPinn+NWOe/wftHIkO'
))
STYLE = zlib.decompress(base64.b64decode(
    b'eNpjYIABRk0gwQzEyaUlIMq5tIQRSBkwMDTYz5opCcYgNlCMDaQqvygvtYiRBchMy0ksYUACChwgsgGmGmg0EMLYcICF'
    b'T5wqTMAIsvA/EPACaZfUtMTSnBIFn8TK1KJpU0XtlyxWtl+1UhPmHHueySftL/tOwmIQquGM6JIgG+DctLQZTug6jBgI'
    b'AEZ0DiO6CgBxYSxO'
))
PAGE = 304.8
def pk(fmt, *args): return st.pack('<'+fmt,*args)
def u(b, at): return st.unpack_from('<I',b,at)[0]
def end(b, at):
    if b[at] != 1: raise ValueError(f'Expected a length-prefixed block at {at}')
    n = u(b,at+1)
    if n<4 or at+1+n>len(b): raise ValueError('Invalid block extent')
    return at+1+n
def block(data): return b'\x01'+pk('I',len(data)+4)+data
def lp(data): return pk('I',len(data)+4)+data
def string(data): return pk('I',len(data))+data
def last(n): return pk('i',n-1)
def sections(file):
    if file[:13]!=b'silhouette05;': raise ValueError('Wrong Studio signature')
    sizes = st.unpack_from('<123Q',file,16)
    if 1024+sum(sizes)!=len(file): raise ValueError('Bad section length table')
    out = []
    at = 1024
    for n in sizes:
        out.append(file[at:at+n])
        at += n
    return out

def components(curve):
    for closed,pts in curve:
        for j in range(len(pts) if closed else len(pts)-1):
            a,b=pts[j],pts[(j+1)%len(pts)]
            yield a[:2], (a[0]+a[4],a[1]+a[5]), (b[0]+b[2],b[1]+b[3]), b[:2]

def bez(a,b,c,d,t):
    v=1-t
    return a*v**3+3*b*t*v*v+3*c*t*t*v+d*t**3

def bounds(curve):
    coords=[[],[]]
    for segment in components(curve):
        for acc,(a,b,c,d) in zip(coords,zip(*segment)):
            acc.extend((a,d))
            A,B,C=-a+3*b-3*c+d, 2*(a-2*b+c), b-a
            disc = B*B-4*A*C
            if abs(A)<1e-11:
                roots = [] if abs(B)<1e-11 else [-C/B]
            elif disc>=0:
                r=math.sqrt(disc)
                roots=[(-B+r)/(2*A),(-B-r)/(2*A)]
            else: roots=[]
            acc.extend(bez(a,b,c,d,t) for t in roots if 0<t<1)
    if not coords[0]: raise ValueError('Empty path')
    return (min(coords[0]),min(coords[1]),max(coords[0]),max(coords[1]))

def ink(color):
    if not color: return b'\x00'
    return b'\x01'+pk('4f',*(t/255 for t in bytes.fromhex(color[1:])),1)
def cut_command(mode):
    if mode=='all': return STYLE[10:52]
    if mode=='ignore': return bytes(1)
    if mode=='union':
        return block(string(b'cutunion')+string(b'Cut Union')+string(b'0')+pk('4fBB',1,0,0,1,1,0))
    raise ValueError('Use all, ignore, or union for cut')

def style(fill,line,mode):
    # The fixture has no stroke or fill. Both optional RGBA records expand the style.
    prop=STYLE[:1]+ink(line)+STYLE[2:10]+cut_command(mode)+STYLE[52:72]+ink(fill)+STYLE[73:329]
    return block(prop)+STYLE[329:]

def geometry(paths):
    local=page=last(len(paths))
    for closed,points in paths:
        head=pk('Bi',closed,len(points)-1)
        edit=[]; flat=[]
        for x,y,ix,iy,ox,oy in points:
            pt=pk('ff',x,y)
            for dx,dy in ((ix,iy),(ox,oy)):
                pt+=pk('Bff',1,dx,dy) if dx or dy else b'\x00'
            edit.append(block(pt+b'\0\0\0'))
            flat.append(pt)
        local+=block(head+b''.join(edit))
        page+=lp(head+b''.join(flat))
    return block(local),block(page)

def record(curve,fill,line,name,mode,serial):
    local,page=geometry(curve)
    a,b,c,d=bounds(curve)
    # The editable geometry uses the same page coordinates as the display copy.
    tr=pk('15fIB',1,0,0,0,1,0,0,0,1,(a+c)/2,(b+d)/2,(c-a)/2,0,0,(d-b)/2,2,0)
    prop=block(b'\x02'+lp(b'\0'+style(fill,line,mode))+local)
    tail=pk('BQ',1,serial)+block(bytes(8))+string(name.encode('utf-8'))+bytes(4)
    tail+=string(uuid.uuid4().hex.encode('ascii'))+bytes(12)+last(0)+bytes(8)
    return block(b'\0'+prop+tr+page+tail)

# Permanent content is part of the template. It is independent of layout input.
TEMPLATE_SHA256 = '112d8d1e9c97f9f9354af9a7104793948cc77713c7a95a1b66a2ff6960620d1c'
PRESET = 'Sticker 38-8-1'
MATERIAL_ID = b'2077d338f6d76430851fd78de18fbbf1'
TOOL_ID = b'3fb10563b77f8a48e750c99a57f7a980'
ROOT_ID = b'862804d4baa475ddd3e68494512776c5'
DEFAULT_PRESET = '38-8-1'
PRESETS = {
    DEFAULT_PRESET: (PRESET, MATERIAL_ID, TOOL_ID, ROOT_ID),
    '16-8-1': ('Sticker 16-8-1', b'9cb69dd0670384ff88d766a33286bbd9',
               b'7d6483841a5c6bbeffee88afd7f50678', b'38519f384fe22b6c77181aeb5d952cc8'),
}
BASE_DOC = sections(BLANK)[0]
OUTLINE_AT, DOT_AT = 15045, 18752
FIXTURES = {
    b'a1e310420de59020187c682d13570a0f': ('outline', OUTLINE_AT, None, 'all'),
    b'93fc410f46a34c577be8cc633bee26be': ('red_dot', DOT_AT, '#DF0B17', 'ignore')
}

# Studio keeps three page records. The primary one has a variable-length
# paper identifier, followed by independent cached media and mat records.
# All dimensions in the document are millimeters, local to the media.
PAPERS = {'12x12': (12., 12.), 'letter': (8.5, 11.)}
REGISTRATIONS = ('5a', 'classic', 'none')


def page_inches(paper='12x12'):
    if paper not in PAPERS:
        raise ValueError('Choose 12 x 12 or US Letter paper')
    return PAPERS[paper]


def reg_at(doc):
    # Native Sheet Maker record. Do not infer layout from an arbitrary file.
    return 287+u(doc,283)


def table_at(doc):
    return end(doc,79)+(966-602)


def outline_at(doc):
    return table_at(doc)+(OUTLINE_AT-966)


def paper_of(doc):
    key=doc[287:reg_at(doc)]
    for paper in PAPERS:
        if key==('constant:'+paper).encode('ascii'): return paper
    raise ValueError('Unknown Sheet Maker paper size')


def registration_of(doc):
    offset=reg_at(doc)
    style=st.unpack_from('<BIBI',doc,offset+5)
    if style==(0,4,0,2) and doc[79+9]==0:return 'none'
    if style==(1,4,0,2):return '5a'
    if style==(1,3,0,1):return 'classic'
    raise ValueError('Invalid Sheet Maker registration settings')


def page_record(paper='12x12',registration='5a',*,cache=None):
    """Return the exact native page record for the selected media and device.

    Letter and square use the same 12-inch cutting mat. Media loads at its
    upper left. The mat record retains the full mat and has larger right and
    bottom margins for Letter. No sticker or registration coordinates scale.
    """
    width,height=page_inches(paper)
    if registration not in REGISTRATIONS:
        raise ValueError('Choose 5a, classic or no registration marks')
    page=bytearray(BASE_DOC[79:602])
    key=('constant:'+paper).encode('ascii') if cache is None else b'auto:auto'
    reg=222
    if paper=='letter':
        # Mirror Studio's single-precision media extents and inset arithmetic.
        # Keep the original 10 mm inset, 8.128 mm arms and 0.5 mm line weight.
        w,h=st.unpack('<2f',pk('2f',width*25.4,height*25.4))
        left,top=st.unpack_from('<2f',page,reg+31)
        right,bottom=st.unpack('<2f',pk('2f',w-left,h-top))
        st.pack_into('<2f',page,reg+39,right,bottom)
        if cache!='mat':st.pack_into('<2f',page,46,w,h)
        mw,mh=st.unpack_from('<2f',page,46)
        st.pack_into('<2f',page,18,mw-right,mh-bottom)
    if registration=='none':
        # Studio retains the last geometry while disabling both the page
        # switch and the nested registration record, including Send caches.
        page[9]=page[reg+5]=0
    elif registration=='classic':
        # Standard, unrotated Type 1. A solid square replaces the upper-left
        # corner arms. The bottom-right marker is absent.
        st.pack_into('<I',page,180,1)
        st.pack_into('<BIBI',page,reg+5,1,3,0,1)
        page[reg+163]=0
    return block(bytes(page[5:204])+string(key)+bytes(page[reg:]))


def _page_caches(tail,paper,registration):
    # The two auto:auto records in the native Send settings have equal
    # lengths. Restrict changes to the known data following the root block.
    if paper=='12x12' and registration=='5a':return tail
    result=bytearray(tail)
    for offset,kind in ((325,'media'),(1199,'mat')):
        stop=end(tail,offset)
        original=page_record(cache=kind)
        updated=page_record(paper,registration,cache=kind)
        if tail[offset:stop]!=original or len(updated)!=len(original):
            raise ValueError('Unexpected cached Studio page record')
        result[offset:stop]=updated
    return bytes(result)


def _print_only_dot():
    """Keep Base's native ellipse, fill and Ignore flag out of the red line group."""
    dot = BASE_DOC[DOT_AT:end(BASE_DOC, DOT_AT)]
    if dot[11] != 1 or dot[23:40] != ink('#FF0000') or dot[48] != 0:
        raise ValueError('Unexpected Base dot style or action')
    # The stroke changes from a flag plus four floats to just a zero flag.
    # Only its four enclosing length fields change. The fill stays byte-exact.
    result = bytearray(dot[:23] + ink(None) + dot[40:])
    for at in (1, 7, 12, 18):
        st.pack_into('<I', result, at, u(dot, at) - 16)
    return bytes(result)


PRINT_ONLY_DOT = _print_only_dot()


def dot_record(paper, flip=None):
    """Move the native, print-only ellipse to the same physical paper corner."""
    if flip is None:
        return PRINT_ONLY_DOT
    axis = ('x', 'y').index(flip)
    rec = bytearray(PRINT_ONLY_DOT)
    tr = end(rec, 6)
    flat = tr + 65
    stop = end(rec, flat)
    # A translation preserves the ellipse's local geometry, winding, handles,
    # native ID, and Ignore action. Update the transform and cached page copy.
    center = st.unpack_from('<f', rec, tr + 36 + 4*axis)[0]
    delta = page_inches(paper)[axis]*25.4 - 2*center
    for offset in (tr+8+12*axis, tr+36+4*axis):
        st.pack_into('<f', rec, offset, st.unpack_from('<f', rec, offset)[0]+delta)
    paths = read_geometry(rec[flat:stop], False)
    for _, nodes in paths:
        for node in nodes:
            node[axis] += delta
    rec[flat:stop] = geometry(paths)[1]
    if len(rec) != len(PRINT_ONLY_DOT):
        raise ValueError('Unexpected alignment dot geometry')
    return bytes(rec)


def saved_dot_flip(doc, paper):
    """Recognize only calibrated rear placements. Earlier projects use the front position."""
    if b'Sheet Maker rear 1' in doc:
        stop = end(doc, table_at(doc)) - (end(BASE_DOC, 966)-end(BASE_DOC, DOT_AT))
        for axis in ('x', 'y'):
            if doc.startswith(dot_record(paper, axis), stop-len(PRINT_ONLY_DOT)):
                return axis
    return None


KISS_PRESET = '16-8-1'
DUAL = 'dual'
BLUE = b'@line:0000FF'
RED = b'@line:FF0000'
NO_LINE = b'@noli:'
DUAL_ROOT = b'1d1d64b75474e4934010e8ae5d493caf'
BLUE_DEFAULT = (16, 8, 1)
RED_DEFAULT = (38, 8, 1)
CUT_FIELDS = ('force.pressure', 'speed', 'nth_pass')


def _cut_profile(key, values=None):
    """Derive document-private material and Tool 1 IDs for a chosen cut.

    Studio can resolve known IDs from its installed library on reopen. Keep
    the original identifiers only for their exact calibrated values. Include
    the color in new identifiers so equal settings still have separate rows.
    """
    name,group,tool,root = choose_preset(key)
    default = BLUE_DEFAULT if key == KISS_PRESET else RED_DEFAULT
    if values is None: values = default
    color = 'Blue' if key == KISS_PRESET else 'Red'
    if not isinstance(values,(tuple,list)) or len(values)!=3:
        raise ValueError(f'{color} cut needs force, speed and passes')
    for field,limit,value in zip(('force','speed','passes'),(40,30,10),values):
        if type(value) is not int or not 1<=value<=limit:
            raise ValueError(f'{color} {field} must be a whole number from 1 to {limit}')
    values=tuple(values)
    if values!=default:
        name=f'Sticker {color} '+ '-'.join(map(str,values))
        def identifier(role):
            seed=b'StickerSheetMaker/cameo5a_t1/v1/'+role+b'/'+name.encode('ascii')
            return hashlib.sha256(seed).hexdigest()[:32].encode('ascii')
        group,tool=identifier(b'group'),identifier(b'cut')
    return name,group,tool,root,values


def _dual_items(items):
    """Reserve the two hairline colors for Tool 1, keeping all fills intact."""
    for curve,fill,line,name,mode in items:
        if mode=='union':
            raise ValueError('Cut by Line Color requires explicit perimeters. Use a closed path with cut=all.')
        if mode=='outer':
            line,mode='#FF0000','all'
        elif mode=='all':
            line='#0000FF'
        elif mode=='ignore' and line in ('#0000FF','#FF0000'):
            # Keep an ignored open line visible in Design without activating it.
            line=None if fill else '#808080'
        yield curve,fill,line,name,mode


def _dual_sections(blue_settings=BLUE_DEFAULT,red_settings=RED_DEFAULT,*,red_kiss=False):
    """Merge the two calibrated material trees under one root as Studio does."""
    data=_preset_sections(KISS_PRESET,blue_settings)
    sheet=_preset_sections(DEFAULT_PRESET,red_settings)
    data[0]=sheet[0]  # Retain the original Standard-mode and device references.
    if red_kiss: data[4]=sheet[4]  # Keep the older active-row cache in sync with Send.
    def sized(payload):
        return pk('Q',len(payload))+payload
    for i in (9,10,11,13):
        def shared(src,root):
            value=src[i][8:]
            if i!=9: value=base64.b64decode(value)
            return value.replace(root,DUAL_ROOT)
        first=shared(data,PRESETS[KISS_PRESET][3])
        second=shared(sheet,ROOT_ID)
        if i==9:
            payload=first+b'\r\n'+second.rsplit(b'\r\n',1)[1]
        else:
            tree=json.loads(first)
            tree['children'].update(json.loads(second)['children'])
            raw=base64.b64encode(json.dumps(tree,ensure_ascii=False,separators=(',',':')).encode())
            payload=b'\r\n'.join(raw[j:j+76] for j in range(0,len(raw),76))
        data[i]=sized(payload)
    return data


def _action_at(doc):
    return end(doc,end(doc,table_at(doc)))


def _read_string(data,at):
    stop=at+4+u(data,at)
    if stop>len(data): raise ValueError('Truncated Studio string')
    return data[at+4:stop],stop


def _action_rows(data):
    """Decode Studio's keyed native action records and the highlighted row."""
    rows={}
    pos=14
    for _ in range(u(data,10)+1):
        outer,pos=_read_string(data,pos)
        stop=pos+u(data,pos)
        inner,body=_read_string(data,pos+4)
        if outer!=b'layer_'+inner or inner in rows or not body<stop<=len(data):
            raise ValueError('Invalid cut assignment')
        rows[inner]=data[body:stop]
        pos=stop
    selected,stop=_read_string(data,pos+1)
    if stop!=len(data): raise ValueError('Unexpected cut selection')
    return rows,pos,selected


def _sticker_colors(red_kiss):
    """Return the inner (also sheet perimeter) and outer inks in cut order."""
    return ('#FF0000','#0000FF') if red_kiss else ('#0000FF','#FF0000')


def _line_keys(items,red_kiss=False):
    # The color index sets execution order. The action map is keyed by color.
    extra=[b'@line:'+line[1:].encode() for _,_,line,_,mode in items if line and mode=='ignore']
    order=[RED,BLUE] if red_kiss else [BLUE,RED]
    return list(dict.fromkeys(order+[NO_LINE]+extra))


def _dual_actions(keys,blue_settings=BLUE_DEFAULT,red_settings=RED_DEFAULT):
    start=_action_at(BASE_DOC)
    source=BASE_DOC[start:end(BASE_DOC,start)]
    _,red_group,red_tool,_,_=_cut_profile(DEFAULT_PRESET,red_settings)
    source=source.replace(MATERIAL_ID,red_group).replace(TOOL_ID,red_tool)
    rows,stop,_=_action_rows(source)
    _,group,tool,_,_=_cut_profile(KISS_PRESET,blue_settings)
    blue_action=rows[b'@ccut:'].replace(red_group,group).replace(red_tool,tool)
    extra={RED:rows[b'@ccut:'], NO_LINE:rows[b'@cnon:'], BLUE:blue_action}
    for color_key in keys:
        extra.setdefault(color_key,rows[b'@cnon:'])
    records=b''.join(string(b'layer_'+key)+lp(string(key)+body) for key,body in extra.items())
    return block(pk('IB',2,0)+last(len(rows)+len(extra))+source[14:stop]+records+b'\0'+string(keys[0]))


def _line_order(doc,at):
    pos=at+9
    for _ in range(u(doc,at+5)+1):
        stop=pos+u(doc,pos)
        if u(doc,pos+4)==2:
            keys=[]
            cursor=pos+12
            for _ in range(u(doc,pos+8)+1):
                key,cursor=_read_string(doc,cursor)
                keys.append(bytes(key))  # The viewer also accepts mutable project buffers.
            if cursor!=stop or len(set(keys))!=len(keys):
                raise ValueError('Invalid line color order')
            return keys
        pos=stop
    raise ValueError('Missing line order')


def _selected_profile(tree, row, key):
    """Follow a saved line's Tool 1 link, then verify the IDs against its values."""
    selected,_=_read_string(row,0)
    for group,material in tree['children'].items():
        tool=material.get('children',{}).get(selected.decode('ascii'))
        if tool is None: continue
        try:
            values=tuple(int(tool['vars'][k]) for k in CUT_FIELDS)
        except (KeyError,TypeError,ValueError) as err:
            raise ValueError('Invalid Tool 1 settings') from err
        profile=_cut_profile(key,values)
        name,group_id,tool_id,_,_=profile
        if (group.encode()!=group_id or selected!=tool_id or material.get('name')!=name or
                tool.get('division_id')!='cameo5a_t1' or tool.get('paction')!='cut' or
                tool['vars'].get('tool.type')!='deepcut'):
            raise ValueError('Incorrect Tool 1 profile for '+name)
        return profile
    raise ValueError('Missing Tool 1 cut profile')


def _dual_settings(secs,at):
    doc=secs[0]
    idx=end(doc,at)
    keys=_line_order(doc,idx)
    if keys[:3] not in ([BLUE,RED,NO_LINE],[RED,BLUE,NO_LINE]):
        raise ValueError('Expected both cut colors followed by no line')
    rows,_,_=_action_rows(doc[at:idx])
    if {k for k in rows if k.startswith(b'@line:') or k==NO_LINE}!=set(keys):
        raise ValueError('Cut lines do not match the color index')
    saved={}
    for i in (10,11,13):
        if len(secs[i])-8!=st.unpack_from('<Q',secs[i])[0]:
            raise ValueError('Invalid material section length')
        tree=json.loads(base64.b64decode(secs[i][8:]))
        for color,key in ((BLUE,KISS_PRESET),(RED,DEFAULT_PRESET)):
            profile=_selected_profile(tree,rows[color],key)
            if profile!=saved.setdefault(color,profile):
                raise ValueError('Inconsistent material sections')
    expected,_,_=_action_rows(_dual_actions(keys,saved[BLUE][-1],saved[RED][-1]))
    groups=[]
    for key in keys:
        if not re.fullmatch(b'@line:[A-F0-9]{6}|@noli:',key) or rows[key]!=expected[key]:
            raise ValueError('Wrong material or enable flag for '+repr(key))
        enabled=key in (BLUE,RED)
        line=None if key==NO_LINE else '#'+key[6:].decode()
        if enabled:
            name,_,_,_,(force,speed,passes)=saved[key]
        else:
            name=force=speed=passes=None
        groups.append(dict(line=line,enabled=enabled,material=name,
                           force=force,speed=speed,passes=passes))
    return dict(mode='line_color',division='cameo5a_t1',groups=groups)


def _stroke(rec):
    if rec[23]==0: return None
    rgb=st.unpack_from('<3f',rec,24)
    return '#'+bytes(round(c*255) for c in rgb).hex().upper()


def base_art(dual=False, paper='12x12'):
    # Use Studio's transformed page coordinates, including the small corner offsets.
    for role,pos,fill,mode in FIXTURES.values():
        r=perimeter_record(True,paper) if role=='outline' else BASE_DOC[pos:end(BASE_DOC,pos)]
        q=end(r,6)+65
        line=(None if role=='red_dot' else '#0000FF') if dual else '#FF0000'
        yield read_geometry(r[q:end(r,q)],False),fill,line,role,mode

def color_index(doc,at,items,line_keys=None,*,draw_dot=True):
    """Extend the existing line and fill indexes, preserving native layer records."""
    additions={
        2:['@line:'+v[2][1:] if v[2] else '@noli:' for v in items],
        3:['@fill:'+v[1][1:] if v[1] else '@nofi:' for v in items],
    }
    parts=[doc[at+5:at+9]]
    pos=at+9
    for _ in range(u(doc,at+5)+1):
        stop=pos+u(doc,pos)
        kind=u(doc,pos+4)
        if kind in additions:
            values=[]
            p=pos+12
            for _ in range(st.unpack_from('<i',doc,pos+8)[0]+1):
                n=u(doc,p)
                values.append(doc[p+4:p+4+n])
                p+=4+n
            if p!=stop: raise ValueError('Unexpected color index length')
            if kind==3 and not draw_dot:
                values=[key for key in values if key!=b'@fill:DF0B17']
            values.extend(v.encode('ascii') for v in additions.pop(kind))
            unique=line_keys if kind==2 and line_keys is not None else dict.fromkeys(values)
            parts.append(lp(pk('I',kind)+last(len(unique))+b''.join(map(string,unique))))
        else:
            parts.append(doc[pos:stop])
        pos=stop
    if pos!=end(doc,at) or additions: raise ValueError('Incomplete color index')
    return block(b''.join(parts))

def choose_preset(key):
    if not isinstance(key,str) or key not in PRESETS:
        raise ValueError('Choose dual, 38-8-1 or 16-8-1')
    return PRESETS[key]

def _preset_sections(key,settings=None):
    """Derive private project data from the immutable calibrated Base."""
    name,group_id,tool_id,root_id,values=_cut_profile(key,settings)
    secs=sections(BLANK)
    if key==DEFAULT_PRESET and values==RED_DEFAULT:
        return secs
    force,speed,passes=map(str,values)
    def relink(data):
        return (data.replace(MATERIAL_ID,group_id).replace(TOOL_ID,tool_id)
                    .replace(ROOT_ID,root_id).replace(PRESET.encode(),name.encode()))
    def sized(data):
        return pk('Q',len(data))+data
    # Material references live after the object table. Never replace artwork bytes.
    split=end(secs[0],966)
    secs[0]=secs[0][:split]+relink(secs[0][split:])
    legacy=bytearray(secs[4])
    st.pack_into('<II',legacy,36,int(speed),int(force))
    # Studio keeps a fixed 120-byte name area in its older active-row cache.
    # The 32-bit pass count and trailing settings remain at fixed offsets.
    st.pack_into('<I',legacy,84,int(passes))
    legacy[260:384]=string(name.encode()).ljust(124,b'\0')
    secs[4]=bytes(legacy)
    # This exact Base contains a single plain CSV group row with no quoted fields.
    head,sep,row=relink(secs[9][8:]).rpartition(b'\r\n')
    fields=row.split(b',')
    if not sep or fields[1]!=name.encode() or fields[2]!=b'desktop' or group_id not in fields:
        raise ValueError('Unexpected template material row')
    columns=head.splitlines()[0].decode('utf-8-sig').split(',')
    values={'(force.pressure)':force,'(speed)':speed,'(nth_pass)':passes}
    for j,column in enumerate(columns):
        if column in values: fields[j]=values[column].encode()
    secs[9]=sized(head+sep+b','.join(fields))
    for i in (10,11,13):
        data=relink(base64.b64decode(secs[i][8:]))
        tree=json.loads(data)
        group=tree['children'][group_id.decode()]
        tool=group['children'][tool_id.decode()]
        for node in (group,tool):
            node['vars'].update({'force.pressure':force,'speed':speed,'nth_pass':passes})
        text=json.dumps(tree,separators=(',',':'),ensure_ascii=False).encode()
        encoded=base64.b64encode(text)
        secs[i]=sized(b'\r\n'.join(encoded[j:j+76] for j in range(0,len(encoded),76)))
    return secs

def _pack_project(secs):
    return BLANK[:16]+pk('123Q',*map(len,secs))+BLANK[1000:1024]+b''.join(secs)

def _vector_preview(items, paper='12x12'):
    return thumbnail(items, paper)


def _prepare(items,preset):
    if preset is not None and preset!=DUAL: choose_preset(preset)
    # The sheet is always blue. A legacy 38 override now applies only to
    # added paths. Explicit red is reserved for individual outer die lines.
    items=list(_dual_items(items))
    if preset==DEFAULT_PRESET:
        items=[(c,f,('#FF0000' if mode=='all' else line),name,mode)
               for c,f,line,name,mode in items]
    return items,DUAL


def build(items,thumbnail=None,*,preset=None,paper='12x12',registration='5a'):
    """Build from placed curves, applying the same defaults as JSON input."""
    items,preset=_prepare(list(items),preset)
    if thumbnail is None: thumbnail=_vector_preview(items+list(base_art(True,paper)), paper)
    return _assemble(items,thumbnail,preset,paper=paper,registration=registration)


def _kiss_sheet(rec):
    if rec[23:40]!=ink('#FF0000'): raise ValueError('Changed template outline')
    return rec[:23]+ink('#0000FF')+rec[40:]


def perimeter_record(red_kiss=True,paper='12x12'):
    """Retain the stepped corner clearances and native identity of the edge."""
    original=BASE_DOC[OUTLINE_AT:end(BASE_DOC,OUTLINE_AT)]
    w,h=page_inches(paper)
    edge=original
    if paper!='12x12':
        # Move opposite corners as complete units. Scaling the perimeter
        # would also shrink the notches around the registration sensors.
        tr=end(original,6)
        flat=tr+65
        end_flat=end(original,flat)
        [(closed,pts)]=read_geometry(original[flat:end_flat],False)
        for p in pts:
            if p[0]>PAGE/2: p[0]-=PAGE-w*25.4
            if p[1]>PAGE/2: p[1]-=PAGE-h*25.4
        curve=[(closed,pts)]
        local,page=geometry(curve)
        a,b,c,d=bounds(curve)
        matrix=pk('15fIB',1,0,0,0,1,0,0,0,1,(a+c)/2,(b+d)/2,(c-a)/2,0,0,(d-b)/2,2,0)
        start=12+u(original,12)
        edge=original[:start]+local+matrix+page+original[end_flat:]
        if len(edge)!=len(original):raise ValueError('Unexpected perimeter geometry')
    return edge if red_kiss else _kiss_sheet(edge)


def _assemble(items,thumbnail,preset,*,records=None,resource=None,
              blue_settings=BLUE_DEFAULT,red_settings=RED_DEFAULT,
              draw_perimeter=True,draw_dot=True,red_kiss=False,
              paper='12x12',registration='5a',trims=None,dot_flip=None):
    if hashlib.sha256(BLANK).hexdigest()!=TEMPLATE_SHA256:
        raise ValueError('Changed sticker template')
    if preset!=DUAL: raise ValueError('Sheet perimeter requires the line-color template')
    secs=_dual_sections(blue_settings,red_settings,red_kiss=red_kiss)
    doc=secs[0]
    root_end=end(doc,13)
    stop=end(doc,966)
    count=u(doc,971)+1
    if records is None:
        records=[record(*item,2000000+i) for i,item in enumerate(items)]
    action=_action_at(doc)
    idx=end(doc,action)
    # These are independent native objects. Omit each disabled object from
    # the table entirely and leave the separate registration record intact.
    count-=int(not draw_perimeter)+int(not draw_dot)
    after_outline=end(doc,OUTLINE_AT)
    outline=perimeter_record(red_kiss,paper) if draw_perimeter else b''
    # Two empty native layer pairs lie between the perimeter and dot.
    tail=outline+doc[after_outline:DOT_AT]+(dot_record(paper,dot_flip) if draw_dot else b'')+doc[end(doc,DOT_AT):stop]
    keys=_line_keys(items,red_kiss)
    table=block(last(count+len(records))+doc[975:OUTLINE_AT]+b''.join(records)+tail)
    prefix=doc[18:79]+page_record(paper,registration)+doc[602:966]
    root=block(prefix+table+doc[stop:action]+_dual_actions(keys,blue_settings,red_settings)+
               color_index(doc,idx,items,keys,draw_dot=draw_dot)+doc[end(doc,idx):root_end])
    secs[0]=doc[:13]+root+_page_caches(doc[root_end:],paper,registration)
    if resource: secs[1]=resource
    if thumbnail: secs[2]=_trim_preview(thumbnail,trims) if resource else thumbnail
    return _pack_project(secs)


"""Convert SVG path data to polylines with relative cubic Bézier handles.

Only the d attribute is consumed. No XML, styles, transforms or units are
interpreted. Input and output use the same coordinate system.
"""

import math
import re


_NUMBER = re.compile(r"[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?")
_SPACE = re.compile(r"[ \t\r\n]*")
_ARITY = dict(M=2, L=2, H=1, V=1, C=6, S=4, Q=4, T=2, A=7, Z=0)


class _Scanner:
    """Read flags separately so compact arc arguments like 0110 work."""

    def __init__(self, text):
        self.s = text
        self.i = 0

    def peek(self):
        self.i = _SPACE.match(self.s, self.i).end()
        return self.s[self.i:self.i + 1]

    def argument(self, allow_comma, flag):
        ch = self.peek()
        if ch == "," and allow_comma:
            self.i += 1
            ch = self.peek()
        if flag:
            if ch not in ("0", "1"):
                raise ValueError(f"Expected an SVG arc flag at character {self.i}")
            self.i += 1
            return int(ch)
        m = _NUMBER.match(self.s, self.i)
        if not m:
            raise ValueError(f"Expected an SVG number at character {self.i}")
        value = float(m.group())
        if not math.isfinite(value):
            raise ValueError(f"Nonfinite SVG number at character {self.i}")
        self.i = m.end()
        return value


def _node(x, y, incoming=(0.0, 0.0)):
    return [x, y, *incoming, 0.0, 0.0]


def _arc(points, rx, ry, rotation, large, sweep, x, y):
    """Append SVG endpoint arc as cubics spanning at most 90 degrees each."""
    x0, y0 = points[-1][:2]
    if (x0, y0) == (x, y):
        return
    rx, ry = abs(rx), abs(ry)
    if not rx or not ry:
        points.append(_node(x, y))
        return
    phi = math.radians(rotation % 360.0)
    c, s = math.cos(phi), math.sin(phi)
    # Work in unit circle coordinates. The chord midpoint to center
    # vector is perpendicular to the chord, with sign chosen by the flags.
    dx, dy = (x0 - x) * 0.5, (y0 - y) * 0.5
    u, v = (c * dx + s * dy) / rx, (-s * dx + c * dy) / ry
    length = math.hypot(u, v)
    if not length or not math.isfinite(length):
        raise ValueError("SVG arc radii are out of numerical range")
    u, v = u / length, v / length
    if length > 1.0:
        rx, ry, length = rx * length, ry * length, 1.0
    k = math.sqrt(1.0 - length * length) * (-1 if large == sweep else 1)
    a, b = length * u - k * v, length * v + k * u
    start = math.atan2(b, a)
    span = 2.0 * math.asin(length)
    if large:
        span = math.tau - span
    count = max(1, math.ceil(4.0 * span / math.tau - 1e-12))
    step = (span if sweep else -span) / count
    arm = (4.0 / 3.0) * math.tan(step / 4.0)

    def vector(i, j):
        return c * rx * i - s * ry * j, s * rx * i + c * ry * j

    i, j = a, b
    for n in range(1, count + 1):
        points[-1][4:] = vector(-arm * j, arm * i)
        angle = start + n * step
        i, j = math.cos(angle), math.sin(angle)
        if n == count:
            px, py = x, y
        else:
            vx, vy = vector(i - a, j - b)
            px, py = x0 + vx, y0 + vy
        points.append(_node(px, py, vector(arm * j, -arm * i)))


def _finish(result, points, closed):
    if len(points) < 2:
        return  # An isolated moveto has no segment to draw.
    if closed and all(math.isclose(p, q, rel_tol=1e-14, abs_tol=1e-12)
                      for p, q in zip(points[0][:2], points[-1][:2])):
        points[0][2:4] = points.pop()[2:4]
        if len(points) == 1:
            # A cubic loop with coincident endpoints needs a second node.
            # Split at t=1/2 by de Casteljau's construction.
            x, y, ix, iy, ox, oy = points[0]
            if not any((ix, iy, ox, oy)):
                return
            mx, my = x + 0.375 * (ox + ix), y + 0.375 * (oy + iy)
            hx, hy = (ix - ox) * 0.125, (iy - oy) * 0.125
            points[0][2:] = [ix / 2, iy / 2, ox / 2, oy / 2]
            points.append([mx, my, -hx, -hy, hx, hy])
    if not all(math.isfinite(n) for point in points for n in point):
        raise ValueError("Nonfinite SVG coordinates or control handles")
    result.append((closed, points))


def parse_path(d):
    """Return [(closed, [[x, y, in_dx, in_dy, out_dx, out_dy], ...]), ...].

    A zero handle pair means no displacement. Explicit repeated endpoints
    on closed paths are merged. Open paths keep their last vertex. Isolated
    moves are ignored. Malformed data raises ValueError.
    """
    if not isinstance(d, str):
        raise TypeError("SVG path data must be a string")
    scan = _Scanner(d)
    result, points = [], []
    x = y = start_x = start_y = 0.0
    command = previous = None
    qx = qy = 0.0

    while (ch := scan.peek()):
        explicit = ch.isalpha()
        if explicit:
            if ch not in "MmLlHhVvCcSsQqTtAaZz":
                raise ValueError(f"Invalid SVG command {ch!r} at character {scan.i}")
            command = ch
            scan.i += 1
        elif not command:
            raise ValueError(f"Expected an SVG command at character {scan.i}")
        op = command.upper()
        if previous is None and op != "M":
            raise ValueError("An SVG path must begin with moveto")
        args = [scan.argument(i > 0 or not explicit, op == "A" and i in (3, 4))
                for i in range(_ARITY[op])]
        bx, by = (x, y) if command.islower() else (0.0, 0.0)

        if op == "M":
            _finish(result, points, False)
            x = start_x = args[0] + bx
            y = start_y = args[1] + by
            points = [_node(x, y)]
            command = "l" if command == "m" else "L"
        elif op == "Z":
            _finish(result, points, True)
            points = []
            x, y = start_x, start_y
            command = None
        else:
            if not points:  # A drawing command may follow closepath.
                points = [_node(x, y)]
            if op == "H":
                nx, ny = args[0] + bx, y
            elif op == "V":
                nx, ny = x, args[0] + by
            else:
                nx, ny = args[-2] + bx, args[-1] + by

            if op in ("C", "S"):
                if op == "C":
                    dx, dy = args[0] + bx - x, args[1] + by - y
                elif previous in ("C", "S"):
                    dx, dy = -points[-1][2], -points[-1][3]
                else:
                    dx, dy = 0.0, 0.0
                points[-1][4:] = [dx, dy]
                points.append(_node(nx, ny, (args[-4] + bx - nx, args[-3] + by - ny)))
            elif op in ("Q", "T"):
                if op == "Q":
                    qx, qy = args[0] + bx, args[1] + by
                elif previous in ("Q", "T"):
                    qx, qy = 2 * x - qx, 2 * y - qy
                else:
                    qx, qy = x, y
                points[-1][4:] = [(qx - x) * (2 / 3), (qy - y) * (2 / 3)]
                points.append(_node(nx, ny, ((qx - nx) * (2 / 3), (qy - ny) * (2 / 3))))
            elif op == "A":
                _arc(points, *args[:5], nx, ny)
            else:
                points.append(_node(nx, ny))
            x, y = nx, ny
        previous = op
    _finish(result, points, False)
    return result


"""Self-contained, vector-derived Studio thumbnail. No raster inputs."""
import math
import struct
import zlib


def _thumb_edges(points, closed, scale):
    """Flatten cubic edges to within a fraction of a supersample."""
    for i in range(len(points) if closed else len(points) - 1):
        a, b = points[i], points[(i + 1) % len(points)]
        p, q = complex(*a[:2]) * scale, complex(*b[:2]) * scale
        h, k = complex(*a[4:]) * scale, complex(*b[2:4]) * scale
        if not h and not k:
            yield p, q
            continue
        r, s = p + h, q + k
        bend = max(abs(p - 2*r + s), abs(r - 2*s + q))
        steps = min(4096, max(1, math.ceil(math.sqrt(3 * bend))))
        prev = p
        for j in range(1, steps + 1):
            t = j / steps
            v = 1 - t
            pt = p*v**3 + 3*r*t*v*v + 3*s*t*t*v + q*t**3
            yield prev, pt
            prev = pt


def _thumb_chunk(kind, data):
    return (struct.pack('>I', len(data)) + kind + data
            + struct.pack('>I', zlib.crc32(kind + data)))


# Keep the native object and material records unchanged. A standard PNG
# text chunk in the project thumbnail carries the non-default rule to the
# independent Print and Cut reader, even after this worker exits.
_TRIM_KEY = b'StickerTrimThou\0'
_COPY_TRIM_KEY = b'StickerCopyTrimThou\0'


def _trim_preview(png,trims=None):
    # Store a single value when possible. Otherwise each value follows its
    # design in the native resource table, regardless of placement order.
    values = [check_trim(n) for n in trims] if trims else [trim_thou()]
    if len(set(values)) == 1:
        values = values[:1]
    if values == [25]:
        return png
    tag = _thumb_chunk(b'tEXt', _TRIM_KEY + b','.join(b'%03d' % n for n in values))
    return png[:33] + tag + png[33:]  # immediately after IHDR


def _scaled_trims(png, poses, trims):
    """Keep scaled contour checks independent of the physical sheet gap.

    A downsized curve can have smaller returns. Retain one texture per
    design and record individual thresholds only when copies differ.
    """
    if not trims or not any(len(p)==5 and p[4]<1 for p in poses):
        return png, trims
    limits = list(trims)
    copies = []
    for p in poses:
        i = p[0]
        scale = min(1., p[4]) if len(p)==5 else 1.
        value = math.floor(trims[i]*scale+1e-9)
        copies.append(value)
        limits[i] = min(limits[i], value)
    if any(limits[p[0]]!=v for p,v in zip(poses,copies)):
        tag = _thumb_chunk(b'tEXt', _COPY_TRIM_KEY + b','.join(b'%03d' % n for n in copies))
        png = png[:33] + tag + png[33:]
    return png, limits


def _read_trims(png, key, offset):
    if not png.startswith(b'tEXt' + key, offset+4):
        return None
    size = struct.unpack_from('>I',png,offset)[0] - len(key)
    if not 3 <= size < 4*4096:
        raise ValueError('Invalid saved trim distance')
    start = offset+8+len(key)
    digits = bytes(png[start:start+size])
    if (not re.fullmatch(rb'[0-9]{3}(?:,[0-9]{3})*', digits)
            or not png.startswith(_thumb_chunk(b'tEXt', key+digits), offset)):
        raise ValueError('Invalid saved trim distance')
    return [check_trim(int(n)) for n in digits.split(b',')]


def _saved_trims(png):
    return _read_trims(png, _TRIM_KEY, 33) or [25]


def _copy_trims(png):
    at = 33
    if png.startswith(b'tEXt' + _TRIM_KEY, at+4):
        at += 12 + struct.unpack_from('>I', png, at)[0]
    return _read_trims(png, _COPY_TRIM_KEY, at)


def _saved_trim(png):
    return min(_saved_trims(png))


def thumbnail(items, paper='12x12'):
    """Render opaque RGB fills and visible hairline strokes at fourfold resolution."""
    media = page_inches(paper)
    width, height = (round(512 * axis / max(media)) for axis in media)
    n = height * 4
    scale = n / (media[1] * 25.4)
    canvas = [bytearray(b'\xff' * (width*12)) for _ in range(n)]

    def span(y, a, b, rgb):
        lo, hi = max(0, math.ceil(a-.5)), min(width*4, math.ceil(b-.5))
        if lo < hi:
            canvas[y][3*lo:3*hi] = rgb * (hi-lo)

    for curve, fill, line, *_ in items:
        if fill:
            rgb = bytes.fromhex(fill[1:])
            crossings = {}
            for closed, pts in curve:
                # Fill closes open contours without using the end handles.
                if not closed and pts:
                    pts = [[*pts[0][:2], 0, 0, *pts[0][4:]], *pts[1:-1], [*pts[-1][:4], 0, 0]]
                for p, q in _thumb_edges(pts, True, scale):
                    if p.imag > q.imag:
                        p, q = q, p
                    for y in range(max(0, math.ceil(p.imag-.5)), min(n, math.ceil(q.imag-.5))):
                        x = p.real + (y+.5-p.imag)*(q.real-p.real)/(q.imag-p.imag)
                        crossings.setdefault(y, []).append(x)
            for y, xs in crossings.items():
                xs.sort()
                for a, b in zip(xs[::2], xs[1::2]):
                    span(y, a, b, rgb)
        if line:
            rgb = bytes.fromhex(line[1:])
            for closed, pts in curve:
                for p, q in _thumb_edges(pts, closed, scale):
                    # A one-pixel stroke with circular joints.
                    delta = q - p
                    steps = min(4*n, max(1, math.ceil(abs(delta))))
                    for j in range(steps + 1):
                        c = p + delta * (j / steps)
                        for y in range(max(0, math.ceil(c.imag-2.5)), min(n, math.ceil(c.imag+1.5))):
                            w = math.sqrt(max(0, 4 - (y+.5-c.imag)**2))
                            span(y, c.real-w, c.real+w, rgb)

    # Box filter 16 samples per output pixel, one channel at a time.
    raw = bytearray()
    for y in range(0, n, 4):
        row = bytearray(width * 3)
        for ch in range(3):
            samples = [r[i::12] for r in canvas[y:y+4] for i in range(ch, 12, 3)]
            row[ch::3] = bytes((sum(s)+8)//16 for s in zip(*samples))
        raw.extend(b'\0' + row)
    header = struct.pack('>IIBBBBB', width, height, 8, 2, 0, 0, 0)
    return (b'\x89PNG\r\n\x1a\n' + _thumb_chunk(b'IHDR', header)
            + _thumb_chunk(b'IDAT', zlib.compress(raw, 9)) + _thumb_chunk(b'IEND', b''))


def read_geometry(data,local):
    """Read a geometry block with size checks at every nesting level."""
    if end(data,0)!=len(data): raise ValueError('Excess geometry data')
    def take(fmt):
        nonlocal pos
        size=st.calcsize('<'+fmt)
        if pos+size>len(data): raise ValueError('Premature end of geometry')
        values=st.unpack_from('<'+fmt,data,pos)
        pos+=size
        return values
    def flag():
        v,=take('B')
        if v>1: raise ValueError('Invalid flag')
        return bool(v)
    def count():
        n,=take('i')
        if not -1<=n<len(data): raise ValueError('Invalid count')
        return n+1
    pos=5
    result=[]
    for _ in range(count()):
        if local:
            subend=end(data,pos)
            pos+=5
        else:
            subend=pos+u(data,pos)
            pos+=4
        closed=flag()
        pts=[]
        for _ in range(count()):
            if local:
                ptend=end(data,pos)
                pos+=5
            p=list(take('ff'))
            for _ in range(2):
                p.extend(take('ff') if flag() else (0.,0.))
            if local:
                take('3B')
                if pos!=ptend: raise ValueError('Point length mismatch')
            if not all(map(math.isfinite,p)): raise ValueError('Nonfinite geometry')
            pts.append(p)
        if pos!=subend: raise ValueError('Subpath length mismatch')
        result.append((closed,pts))
    if pos!=len(data): raise ValueError('Path length mismatch')
    return result

def sticker_settings(secs):
    doc=secs[0]
    if doc[79:end(doc,79)]!=page_record(paper_of(doc),registration_of(doc)):
        raise ValueError('Page or registration mark settings differ from Base')
    action=_action_at(doc)
    if u(doc,action+5)==2:
        return _dual_settings(secs,action)
    if u(doc,action+5)!=6: raise ValueError('Unsupported Send mode')
    saved=secs[4][264:264+u(secs[4],260)]
    links=doc[end(doc,13):]
    for key,(name,group_id,tool_id,_) in PRESETS.items():
        if saved==name.encode() and group_id in links and tool_id in links:
            break
    else: raise ValueError('Missing or mismatched sticker material link')
    expected=list(map(int,key.split('-')))
    # A Studio resave can put 33 in the older force field. The active CAMEO
    # profile is independent of that legacy copy. Report both values.
    for i in (10,11,13):
        data=secs[i]
        if st.unpack_from('<Q',data)[0]!=len(data)-8:
            raise ValueError('Damaged material length')
        tree=json.loads(base64.b64decode(data[8:]))
        group=tree['children'].get(group_id.decode(),{})
        tool=group.get('children',{}).get(tool_id.decode(),{})
        if group.get('name')!=name or tool.get('division_id')!='cameo5a_t1' or tool.get('paction')!='cut':
            raise ValueError('Wrong Tool 1 profile')
        settings=tool['vars']
        vals=[int(settings[k]) for k in ('force.pressure','speed','nth_pass')]
        if vals!=expected: raise ValueError('Wrong Tool 1 cut settings for '+name)
    return dict(material=name,division=tool['division_id'],force=vals[0],speed=vals[1],passes=vals[2],
                legacy_force=u(secs[4],40),legacy_speed=u(secs[4],36))

def inspect_file(blob):
    """Check the calibrated template, then inspect added artwork separately."""
    secs=sections(blob)
    doc=secs[0]
    if doc[:13]!=BLANK[:13]: raise ValueError('No document header')
    root=end(doc,13)
    width,height=st.unpack_from('<2f',doc,end(doc,18)+46)
    settings=sticker_settings(secs)
    dual=settings.get('mode')=='line_color'
    if dual:
        line_groups={row['line']:row for row in settings['groups']}
        for row in line_groups.values():
            row['objects']=row['contours']=0
    if not secs[2].startswith(b'\x89PNG\r\n\x1a\n'): raise ValueError('Missing preview')
    paper=paper_of(doc)
    stop=end(doc,table_at(doc))
    if stop>root: raise ValueError('Object table exceeds root')
    report=[]
    fixed={}
    red_kiss=dual and settings['groups'][0]['line']=='#FF0000'
    trims=_saved_trims(secs[2])
    trim=min(trims)
    with trim_distance(trim):
        flat,stickers,ids,clearance=_read_sticker_groups(doc,secs,red_kiss,trims)
    layers=[]
    pairs=0
    for r in flat:
        if r[11]==36:
            key=r[460:492]
            if r[599:606]==b'Layer 1':
                layers.append(key)
            elif r[599:606]==b'Layer 0' and layers and layers.pop()==key:
                pairs+=1
            else: raise ValueError('Invalid layer boundary')
            continue
        if not layers: raise ValueError('Object outside its layer')
        command=48 if r[23] else 32
        mode=next((m for m in ('all','ignore','union') if r.startswith(cut_command(m),command)),None)
        if mode is None: raise ValueError('Unknown cut operation')
        tr=end(r,6)
        q=tr+65
        tail=end(r,q)
        page=read_geometry(r[q:tail],False)
        name_off=end(r,tail+9)
        n=u(r,name_off)
        name=r[name_off+4:name_off+4+n].decode('utf-8')
        ident=r[name_off+n+12:name_off+n+44]
        if not re.fullmatch(b'[0-9a-f]{32}',ident) or ident in ids: raise ValueError('Missing or duplicate object ID')
        ids.add(ident)
        line=_stroke(r)
        if dual:
            group=line_groups.get(line)
            if group is None or group['enabled']!=(mode!='ignore'):
                raise ValueError('Cut action differs from line assignment for '+name)
            group['objects']+=1
            group['contours']+=len(page)
        if ident in FIXTURES:
            role,ref_pos,fill,wanted=FIXTURES[ident]
            ref=BASE_DOC[ref_pos:end(BASE_DOC,ref_pos)]
            if dual and role=='red_dot': ref=dot_record(paper,saved_dot_flip(doc,paper))
            if role=='outline': ref=perimeter_record(not dual or line!='#0000FF',paper)
            # Studio can update the selection metadata and serial on resave.
            if (mode!=wanted or r[:tr+60]!=ref[:tr+60] or r[q:tail]!=ref[q:tail]
                    or r[tail+9:]!=ref[tail+9:]):
                raise ValueError('Changed template object or cut mode: '+role)
            fixed[role]=dict(cut=mode,fill=fill,line=line,box_mm=[round(t,5) for t in bounds(page)])
            continue
        if dual and mode!='ignore' and (line not in ('#0000FF','#FF0000') or mode!='all'):
            raise ValueError('Unknown sticker cut assignment')
        if r[11]!=2: raise ValueError('Unsupported non-polygon artwork')
        start=12+u(r,12)
        if end(r,start)!=tr: raise ValueError('Broken editable path boundary')
        picture=bitmap_info(r)
        if picture:
            if mode!='ignore' or line: raise ValueError('Unexpected bitmap cut')
            report.append(dict(name=name,cut=mode,line=line,contours=1,nodes=4,
                               open_paths=0,box_mm=list(bounds(page)),pixels=list(picture[1:3])))
            continue
        if st.unpack_from('<9f',r,tr)!=(1,0,0,0,1,0,0,0,1):
            raise ValueError('Inspector requires untransformed artwork')
        editable=read_geometry(r[start:tr],True)
        if len(page)!=len(editable): raise ValueError('Different contour counts')
        delta=0.
        for (ca,pa),(cb,pb) in zip(editable,page):
            if ca!=cb or len(pa)!=len(pb): raise ValueError('Mismatched contours')
            for va,vb in zip(pa,pb):
                delta=max(delta,max(abs(x-y) for x,y in zip(va,vb)))
        if delta>.001: raise ValueError('Editable and display coordinates disagree')
        box=bounds(editable)
        report.append(dict(name=name,cut=mode,line=line,contours=len(editable),nodes=sum(len(p) for _,p in editable),
                           open_paths=sum(not closed for closed,_ in editable),
                           box_mm=[round(t,5) for t in box],
                           width_in=round((box[2]-box[0])/25.4,6),
                           height_in=round((box[3]-box[1])/25.4,6),
                           max_difference_mm=round(delta,8),
                           edit_sha256=hashlib.sha256(r[start:tr]).hexdigest()))
    if layers or pairs!=26: raise ValueError('Unexpected layer layout or unaccounted bytes')
    if len(fixed)!=2 and not stickers: raise ValueError('Missing template outline or dot')
    if stickers and 'outline' in fixed and fixed['outline']['line']!=_sticker_colors(red_kiss)[0]:
        raise ValueError('Sheet must be kiss cut')
    return dict(sticker_groups=stickers,clearance_mm=clearance,self_gap_in=trim/1000,version=st.unpack_from('<Q',blob,1000)[0],page_mm=[round(width,3),round(height,3)],
                paper=paper,registration=registration_of(doc),
                registration_marks='Base.studio3' if registration_of(doc)=='5a' else 'classic',
                cut_settings=settings,template_objects=fixed,
                total_objects=len(report)+len(fixed),object_count=len(report),objects=report)


OUTLINE = r'''
# Windows GDI+ text outlines. Output is a single SVG path's d attribute,
# at 1024 drawing units per em. Each contour is closed, including counters.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Text,
    [string]$Font = 'Arial',
    [switch]$Bold,
    [switch]$Italic
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if ([string]::IsNullOrWhiteSpace($Text)) { throw 'Text must contain a visible character.' }
if ([string]::IsNullOrWhiteSpace($Font)) { throw 'A font family is required.' }
$family = $path = $format = $null
try {
    try { $family = [System.Drawing.FontFamily]::new($Font) }
    catch { throw "Font family '$Font' is unavailable to GDI+. Choose an installed font family." }
    $style = 0
    if ($Bold) { $style += 1 }
    if ($Italic) { $style += 2 }
    if (!$family.IsStyleAvailable([System.Drawing.FontStyle]$style)) {
        throw "Requested style unavailable for font family '$Font'."
    }
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $format = [System.Drawing.StringFormat]::GenericTypographic
    $path.AddString($Text, $family, $style, 1024.0, [System.Drawing.PointF]::Empty, $format)
    if (!$path.PointCount) { throw 'No glyph outlines found.' }
    $points = $path.PathPoints
    $types = $path.PathTypes
    $culture = [System.Globalization.CultureInfo]::InvariantCulture
    $svg = [System.Text.StringBuilder]::new()
    $open = $false
    for ($i = 0; $i -lt $points.Length; ) {
        $kind = $types[$i] -band 7
        if ($kind -eq 0) {
            if ($open) { [void]$svg.Append('Z') }
            $open = $true
            [void]$svg.Append('M')
        } elseif ($kind -eq 1) {
            [void]$svg.Append('L')
        } elseif ($kind -eq 3) {
            [void]$svg.Append('C')
        } else {
            throw "Unexpected outline command $kind."
        }
        $n = if ($kind -eq 3) { 3 } else { 1 }
        for ($j = 0; $j -lt $n; $j++) {
            if ($i -ge $points.Length -or (($types[$i] -band 7) -ne $kind)) {
                throw 'Incomplete glyph outline.'
            }
            $p = $points[$i]
            [void]$svg.AppendFormat($culture, ' {0:R} {1:R}', $p.X, $p.Y)
            $i++
        }
        if ($types[$i - 1] -band 128) {
            [void]$svg.Append('Z')
            $open = $false
        }
    }
    if ($open) { [void]$svg.Append('Z') }
    $svg.ToString()
} finally {
    foreach ($object in @($format, $path, $family)) {
        if ($null -ne $object) { $object.Dispose() }
    }
}

'''

import argparse
import json
import shutil
import subprocess
import tempfile
from functools import lru_cache

@lru_cache(maxsize=64)
def lettering(text,font='Arial',bold=False,italic=False):
    """Use the local Windows font file via GDI+. Store outlines, not a font dependency."""
    shell=shutil.which('pwsh')
    if not shell: raise ValueError('Text conversion needs Windows with PowerShell 7 (pwsh). Pre-outline the text as paths on other systems.')
    if not isinstance(text,str) or not text.strip() or any(c in text for c in '\r\n\0'):
        raise ValueError('Use one visible line of text per object')
    if not isinstance(font,str) or not font.strip(): raise ValueError('Choose an installed font family')
    with tempfile.TemporaryDirectory() as folder:
        helper=Path(folder)/'outline.ps1'
        helper.write_text(OUTLINE,encoding='utf-8')
        cmd=[shell,'-NoProfile','-NonInteractive','-File',str(helper),'-Text',text,'-Font',font]
        if bold: cmd.append('-Bold')
        if italic: cmd.append('-Italic')
        run=subprocess.run(cmd,capture_output=True,timeout=45)
    if run.returncode: raise ValueError(run.stderr.decode('utf-8','replace')[-1000:])
    return parse_path(run.stdout.decode('ascii').strip())

def ellipse(cx,cy,rx,ry):
    return f'M {cx-rx} {cy} a {rx} {ry} 0 0 1 {2*rx} 0 a {rx} {ry} 0 0 1 {-2*rx} 0 z'

def number(v,positive=False):
    if type(v) not in (float,int) or not math.isfinite(v) or positive and v<=0:
        raise ValueError(f'Expected a {"positive " if positive else ""}finite number, got {v!r}')
    return float(v)

def color(v):
    if v is None or v=='none': return None
    if not isinstance(v,str) or not re.fullmatch('#[0-9A-Fa-f]{6}',v): raise ValueError('Use #RRGGBB colors or null')
    return v.upper()

def placed(curve,x,y,w=None,h=None,angle=0):
    """Fit the ink bounds, then rotate clockwise around center in page coordinates."""
    a,b,c,d=bounds(curve)
    if w is not None and c-a<=1e-10 or h is not None and d-b<=1e-10:
        raise ValueError('Cannot resize a zero extent. Supply only the nonzero dimension.')
    sx=number(w,True)/(c-a) if w is not None else None
    sy=number(h,True)/(d-b) if h is not None else None
    sx,sy=sx or sy or 1.,sy or sx or 1.
    co,si=math.cos(math.radians(angle)),math.sin(math.radians(angle))
    def vec(i,j): return [i*sx*co-j*sy*si,i*sx*si+j*sy*co]
    def point(p):
        dx,dy=vec(p[0]-(a+c)*.5,p[1]-(b+d)*.5)
        return [x+(c-a)*sx*.5+dx,y+(d-b)*sy*.5+dy,*vec(*p[2:4]),*vec(*p[4:6])]
    return [(closed,[point(p) for p in nodes]) for closed,nodes in curve]

def allowed_fields(obj,fields):
    if not isinstance(obj,dict): raise ValueError('Expected a JSON object')
    extra=set(obj)-set(fields.split())
    if extra: raise ValueError('Unrecognized keys: '+', '.join(sorted(extra)))

def layout(spec):
    allowed_fields(spec,'units objects margin preset paper registration')
    width,height=(v*25.4 for v in page_inches(spec.get('paper','12x12')))
    if spec.get('registration','5a') not in REGISTRATIONS:
        raise ValueError('Choose 5a, classic or no registration marks')
    if spec.get('preset')!=DUAL: choose_preset(spec.get('preset',DEFAULT_PRESET))
    unit={'in':25.4,'mm':1.,'cm':10.}.get(spec.get('units','in'))
    if not unit: raise ValueError('Choose in, mm, or cm')
    margin=number(spec.get('margin',0))*unit
    if not 0<=margin<min(width,height)/2: raise ValueError('Invalid page margin')
    if not isinstance(spec.get('objects'),list): raise ValueError('Supply objects as an array')
    items=[]
    point_count=0
    for i,obj in enumerate(spec['objects'],1):
        kind=obj.get('type','path')
        fields={'path':'d','text':'text font bold italic','rect':'radius','ellipse':'','circle':'','line':''}
        if kind not in fields: raise ValueError('Unknown type '+str(kind))
        allowed_fields(obj,'type name x y width height fill line repeat rotate cut '+fields[kind])
        mode=obj.get('cut','all')
        if mode!='outer': cut_command(mode)
        x,y=number(obj.get('x',0))*unit,number(obj.get('y',0))*unit
        w=number(obj['width'],True)*unit if 'width' in obj else None
        h=number(obj['height'],True)*unit if 'height' in obj else None
        angle=number(obj.get('rotate',0))
        if kind in ('path','text'):
            if kind=='text':
                if not w and not h: raise ValueError('Text needs a width or height')
                curve=lettering(obj['text'],obj.get('font','Arial'),obj.get('bold',False),obj.get('italic',False))
            else:
                curve=parse_path(obj['d'])
                if not w and not h:
                    curve=[(closed,[[n*unit for n in p] for p in pts]) for closed,pts in curve]
        elif kind=='line':
            if bool(w)==bool(h): raise ValueError('Set width for a horizontal line or height for a vertical line')
            curve=parse_path(f'M0 0L{w or 0} {h or 0}')
        elif kind in ('ellipse','circle'):
            if kind=='circle':
                if w and h and w!=h: raise ValueError('Circle must have equal extents')
                w=h=w or h
            if not w or not h: raise ValueError('Provide both ellipse dimensions or a circle diameter in width')
            curve=parse_path(ellipse(0,0,w/2,h/2))
        elif kind=='rect':
            if not w or not h: raise ValueError('Rectangle needs both dimensions')
            r=number(obj.get('radius',0))*unit
            if not 0<=2*r<=min(w,h)+1e-9: raise ValueError('Invalid corner radius')
            if r:
                arc=f'A{r} {r} 0 0 1 '
                curve=parse_path(f'M{r} 0 H{w-r} {arc}{w} {r} V{h-r} {arc}{w-r} {h} H{r} {arc}0 {h-r} V{r} {arc}{r} 0 Z')
            else: curve=parse_path(f'M0 0 H{w} V{h} H0 Z')
        if not curve: raise ValueError('Path has no geometry')
        fill=color(obj.get('fill'))
        line=color(obj.get('line',None if fill else '#FF0000'))
        if not (fill or line): raise ValueError('Object needs a visible fill or outline')
        name=obj.get('name',obj.get('text',f'{kind.title()} {i}'))
        if not isinstance(name,str) or not 1<=len(name.encode())<=200 or any(ord(c)<32 for c in name):
            raise ValueError('Use a short, visible object name')
        repeat=obj.get('repeat',{})
        allowed_fields(repeat,'columns rows dx dy')
        cols,rows=repeat.get('columns',1),repeat.get('rows',1)
        if any(type(v)!=int or v<1 for v in (cols,rows)) or len(items)+cols*rows>5000:
            raise ValueError('Use positive integer counts and at most 5000 objects')
        dx,dy=number(repeat.get('dx',0))*unit,number(repeat.get('dy',0))*unit
        if cols>1 and not dx or rows>1 and not dy: raise ValueError('Give repeats a nonzero pitch')
        point_count+=sum(len(p) for _,p in curve)*cols*rows
        if point_count>500000: raise ValueError('Layout exceeds the 500,000 point guard')
        for row in range(rows):
            for col in range(cols):
                c=placed(curve,x+col*dx,y+row*dy,w,h,angle)
                if any(not math.isfinite(n) or abs(n)>1e5 for _,pts in c for pt in pts for n in pt):
                    raise ValueError('Invalid control point')
                a,b,right,bottom=bounds(c)
                if max(right-a,bottom-b)<.001: raise ValueError('Degenerate shape')
                if min(a,b,width-right,height-bottom)<margin-1e-5: raise ValueError(f'{name} exceeds page or margin')
                label=name if cols*rows==1 else f'{name} {1+row*cols+col}'
                items.append((c,fill,line,label,mode))
    return items

def generate(spec):
    items,preset=_prepare(layout(spec),spec.get('preset'))
    paper=spec.get('paper','12x12')
    preview=thumbnail(items+list(base_art(preset==DUAL,paper)),paper) if items or preset==DUAL else None
    blob=_assemble(items,preview,preset,paper=paper,registration=spec.get('registration','5a'))
    report=inspect_file(blob)
    cut=report['cut_settings']
    if preset==DUAL:
        if cut.get('mode')!='line_color' or report['template_objects']['outline']['line']!='#0000FF':
            raise ValueError('Expected a blue sheet kiss cut')
    elif cut['material']!=PRESETS[preset][0] or (cut['legacy_force'],cut['legacy_speed'])!=(cut['force'],cut['speed']):
        raise ValueError('Inconsistent saved cut defaults')
    if report['object_count']!=len(items): raise ValueError('Object count mismatch')
    for item,r in zip(items,report['objects']):
        if item[2]!=r['line'] or item[3]!=r['name'] or item[4]!=r['cut'] or max(abs(a-b) for a,b in zip(bounds(item[0]),r['box_mm']))>.001:
            raise ValueError('Failed geometry readback')
    return blob



try:
    import numpy as np
    from PIL import Image, ImageDraw, ImageFilter, ImageOps
except ImportError as err:
    raise ImportError("Install the PNG dependencies with python -m pip install numpy Pillow") from err


def _outside_fill(passable):
    """Flood from the padded frame. Run components keep enclosed whites intact."""
    h,w = passable.shape
    mask = np.ones((h+2,w+4),bool)
    mask[1:-1,2:-2] = passable
    mask[:,0] = mask[:,-1] = False
    out = np.zeros_like(mask)
    prev, spans, parent = [], [], []
    def find(i):
        while parent[i]!=i:
            parent[i]=parent[parent[i]]
            i=parent[i]
        return i
    for y,row in enumerate(mask):
        ends=np.flatnonzero(row[1:]!=row[:-1])+1
        curr=[]
        j=0
        for a,b in ends.reshape((-1,2)).tolist():
            while j<len(prev) and prev[j][1]<=a: j+=1
            idx=len(parent)
            parent.append(idx)
            k=j
            while k<len(prev) and prev[k][0]<b:
                other=find(prev[k][2])
                first=find(idx)
                parent[max(other,first)]=min(other,first)
                k+=1
            curr.append((a,b,idx))
            spans.append((y,a,b))
        prev=curr
    for i,(y,a,b) in enumerate(spans):
        if find(i)==0: out[y,a:b]=True
    return out[1:-1,2:-2]


IMAGE_TYPES = ('PNG', 'JPEG', 'WEBP')
IMAGE_SUFFIXES = ('.png', '.webp', '.jpg', '.jpeg')
EDGE_MODES = ('none', 'background', 'shadow', 'shadow_border')


def edge_policy(mode, aggression=50):
    """Return the part of the import settings that can change the pixels."""
    if type(aggression) is not int or not 0 <= aggression <= 100:
        raise ValueError('Edge aggression must be a whole number from 0 to 100.')
    return mode, aggression if mode in EDGE_MODES[1:] else 50


def default_smoothness(mode):
    # Preserve historical command-line inputs using the old white-border policy.
    return 100 if mode in EDGE_MODES else 50


def read_sticker(source, border, threshold=245, *, aggression=50):
    """Use exactly the same upright pixels for tracing, previews and export."""
    with Image.open(source) as image:
        if image.format not in IMAGE_TYPES or getattr(image, 'is_animated', False):
            raise ValueError('Choose a still PNG, JPG or WebP image.')
        return clean_sticker(image, border, threshold, aggression=aggression)


def _trim_art(image, box):
    result = image if box == (0, 0, *image.size) else image.crop(box)
    # The editor maps normalized strokes through upright, full-resolution
    # source pixels when a different edge setting moves the cropped bounds.
    result.info['crop_px'] = [box[0], box[1], result.width, result.height]
    return result


def clean_sticker(image, border='auto', threshold=245, *, aggression=50):
    """Apply the import policy before trimming the transparent margins."""
    border, aggression = edge_policy(border, aggression)
    if border in EDGE_MODES:
        rgba = ImageOps.exif_transpose(image).convert('RGBA')
        alpha = rgba.getchannel('A')
        removed = 0
        if border != 'none':
            import rust_edge
            before = sum(alpha.histogram()[32:])
            rgba = rust_edge.apply(rgba, border, aggression)
            alpha = rgba.getchannel('A')
            removed = max(0, before-sum(alpha.histogram()[32:]))
        box = alpha.point([0]*32+[255]*224).getbbox()
        if box is None or alpha.getextrema()[1] < 128:
            raise ValueError('No opaque artwork found. Try adding the file with Edge Detection set to None.')
        return _trim_art(rgba, box), removed
    # Keep older command-line jobs and serialized inputs reproducible.
    if border not in ('auto','remove','keep') or not 0<=threshold<=255:
        raise ValueError('Invalid white border policy or threshold')
    pixels=np.asarray(ImageOps.exif_transpose(image).convert('RGBA')).copy()
    alpha=pixels[:,:,3]
    if alpha.max()<32: raise ValueError('The PNG is empty or nearly invisible')
    white=pixels[:,:,:3].min(axis=2)>=threshold
    removed=0
    if border!='keep' and white.any():
        clear=alpha<32
        outside=_outside_fill(white | clear)
        # On cutout PNGs require a mostly white rim. A white ear or spot
        # reaching the silhouette on a colored drawing is usually intentional.
        opaque=alpha>=128
        padded=np.pad(opaque,1)
        rim=opaque & ~(padded[:-2,1:-1] & padded[2:,1:-1] &
                       padded[1:-1,:-2] & padded[1:-1,2:])
        fraction=np.count_nonzero(rim & white & outside)/max(1,int(rim.sum()))
        if border=='remove' or fraction>=.65:
            erase=outside & (white | clear)
            removed=int(np.count_nonzero(erase & (alpha>=32)))
            alpha[erase]=0
    if alpha.max()<128:
        raise ValueError('No opaque art left. Try --border keep for white artwork.')
    image=Image.fromarray(pixels)
    box=Image.fromarray((alpha>=32).astype('uint8')).getbbox()
    return _trim_art(image,box),removed


def _level_edges(a,level):
    """Subpixel crossings on the horizontal and vertical grid edges."""
    pairs = rust_contour.crossings(a,level) if rust_contour else NotImplemented
    if pairs is NotImplemented:
        sel=a>=level
        y,x=np.divmod(np.flatnonzero(sel[:,1:]!=sel[:,:-1]),sel.shape[1]-1)
        v,u=np.divmod(np.flatnonzero(sel[1:,:]!=sel[:-1,:]),sel.shape[1])
    else:
        x,y,u,v = pairs
    dx=(level-a[y,x])/(a[y,x+1]-a[y,x])
    dy=(level-a[v,u])/(a[v+1,u]-a[v,u])
    return x,y,dx,u,v,dy


def _level_loops(field,level,x,y,u,v,coords):
    """Reference traversal, keeping the high side connected at saddles."""
    w=field.shape[1]
    cells={}
    for side,code,offset in ((0,y*w+x,0),(2,(y-1)*w+x,0),
                             (3,v*w+u,len(x)),(1,v*w+u-1,len(x))):
        for i,j in enumerate(code.tolist(),offset):
            cells.setdefault(j,[]).append((side,i))
    adj=[[] for _ in coords]
    def pair(i,j):
        adj[i].append(j)
        adj[j].append(i)
    raw=field.ravel()
    for j,hits in cells.items():
        if len(hits)==2: pair(hits[0][1],hits[1][1])
        elif len(hits)==4:
            a,b,c,d=[idx for side,idx in sorted(hits)]
            if raw[j]>=level: pair(a,b); pair(c,d)
            else: pair(a,d); pair(b,c)
        else: raise ValueError('Open edge at trace frame')
    visited=set()
    for i in range(len(coords)):
        if i in visited: continue
        p=[]
        k=i
        while k not in visited:
            visited.add(k)
            p.append(k)
            a,b=adj[k]
            k=b if a in visited else a
        yield p


def _level_ring(field,level,*,interiors=False):
    """Trace the exterior and optionally the enclosed loops in the same pass."""
    x,y,dx,u,v,dy=_level_edges(field,level)
    coords=np.column_stack((np.r_[x+dx,u],np.r_[y,v+dy]))
    if len(coords)<3: raise ValueError('No traceable sticker outline')
    paths = rust_level.loops(field,level,x,y,u,v) if rust_level else NotImplemented
    if paths is NotImplemented:
        paths = _level_loops(field,level,x,y,u,v,coords)
    loops=[]
    for p in paths:
        poly=coords[p]
        area=np.sum(poly[:,0]*np.roll(poly[:,1],-1)-poly[:,1]*np.roll(poly[:,0],-1))
        loops.append((abs(area),poly if area>0 else poly[::-1]))
    loops.sort(key=lambda it:-it[0])
    ring=loops[0][1]
    for _,loop in loops[1:]:
        x,y=loop[0]
        p=ring
        q=np.roll(ring,-1,axis=0)
        j=(p[:,1]>y)!=(q[:,1]>y)
        if np.count_nonzero(x<p[j,0]+(q[j,0]-p[j,0])*(y-p[j,1])/(q[j,1]-p[j,1]))%2==0:
            raise ValueError('Separate islands of artwork remain after offset. Supply one connected sticker or join the islands.')
    def unique(points):
        return points[np.linalg.norm(points-np.roll(points,1,axis=0),axis=1)>1e-6]
    if interiors:
        return tuple(unique(loop) for _,loop in loops)
    return unique(ring)


def _art_regions(mask):
    """Run-length connected components on visible alpha, including diagonal links."""
    spans=[]
    parent=[]
    prev=[]
    def root(j):
        while parent[j]!=j:
            parent[j]=parent[parent[j]]
            j=parent[j]
        return j
    for y,row in enumerate(mask):
        ends=np.flatnonzero(np.diff(np.r_[False,row,False])).reshape(-1,2)
        j=0
        curr=[]
        for lo,hi in ends.tolist():
            while j<len(prev) and prev[j][1]<lo: j+=1
            idx=len(parent)
            parent.append(idx)
            k=j
            while k<len(prev) and prev[k][0]<=hi:
                a,b=root(prev[k][2]),root(idx)
                parent[max(a,b)]=min(a,b)
                k+=1
            curr.append((lo,hi,idx))
            spans.append((y,lo,hi))
        prev=curr
    regions={}
    for j,span in enumerate(spans):
        regions.setdefault(root(j),[]).append(span)
    return sorted(regions.values(),key=lambda group:-sum(b-a for _,a,b in group))


@preview_cache.anchors
def _support_anchors(im,width,height,diameter):
    """Choose physical anchor points well inside each region and the main body.
    Square erosion provides a conservative bound on the available disk radius."""
    mask=np.asarray(im.getchannel('A'))>=128
    parts=_art_regions(mask)
    if not parts: raise ValueError('No opaque artwork to trace')
    if len(parts)==1: return []
    pitch=max(.105,max(width,height)/960)
    px,py=width/im.width,height/im.height
    def core(runs,main=False):
        top=min(item[0] for item in runs)
        bottom=max(item[0] for item in runs)+1
        left=min(item[1] for item in runs)
        right=max(item[2] for item in runs)
        local=np.zeros((bottom-top,right-left),dtype=np.uint8)
        for y,a,b in runs: local[y-top,a-left:b-left]=255
        w,h=(right-left)*px,(bottom-top)*py
        nx,ny=max(1,round(w/pitch)),max(1,round(h/pitch))
        arr=np.asarray(Image.fromarray(local).resize((nx,ny),Image.Resampling.BOX))>=128
        if not arr.any():
            y,a,b=max(runs,key=lambda item:item[2]-item[1])
            return np.array([[(a+b)*px*.5,(y+.5)*py]])
        # Keep the largest part of the eroded core. Fine flame tips, ears
        # and whiskers are poor attachment points on an otherwise solid body.
        wanted=(diameter*.56 if main else diameter*.43)
        for _ in range(min(min(nx,ny)//2,math.ceil(wanted/pitch))):
            buf=np.pad(arr,1)
            mid=buf[1:-1,:]&buf[:-2,:]&buf[2:,:]
            smaller=mid[:,1:-1]&mid[:,:-2]&mid[:,2:]
            if not smaller.any(): break
            arr=smaller
        if main:
            main_runs=_art_regions(arr)[0]
            arr=np.zeros_like(arr)
            for y,a,b in main_runs: arr[y,a:b]=True
        y,x=np.nonzero(arr)
        return np.column_stack((left*px+(x+.5)*(w/nx),top*py+(y+.5)*(h/ny)))
    root=core(parts[0],True)
    centers=[]
    for runs in parts[1:]:
        deep=core(runs)
        dist=np.linalg.norm(deep-deep.mean(0),axis=1)
        centers.append(deep[dist.argmin()])
    centers=np.array(centers)
    # Favor the normal of the nearest side of the main body. This joins
    # floating details below their bases instead of to neighboring tips.
    relative=(centers-(root.max(0)+root.min(0))/2)/np.maximum(pitch,np.ptp(root,axis=0))
    weights=np.ones_like(centers)
    weights[np.arange(len(centers)),np.argmin(np.abs(relative),axis=1)]=3.
    costs=np.empty(len(centers))
    to=np.empty_like(centers)
    for j,a in enumerate(centers):
        d=np.sum((root-a)**2*weights[j],axis=1)
        nearest=d.argmin()
        costs[j],to[j]=d[nearest],root[nearest]
    # Each new island connects to an already supported core. Cache the
    # shortest available edge and prefer the body when costs are similar.
    links=[]
    used=np.zeros(len(centers),bool)
    for _ in centers:
        idx=int(np.argmin(costs))
        a=centers[idx]
        links.append((a,to[idx].copy()))
        used[idx]=True
        delta=np.sum((centers-a)**2*weights,axis=1)*1.3
        better=(delta<costs)&~used
        costs[better]=delta[better]
        to[better]=a
        costs[used]=np.inf
    return links


def _support_field(band,sx,sy,pad,radius,links,diameter):
    """Blend flared, rounded connectors into the offset field only.
    The source bitmap and its transparent gaps are never painted."""
    phi=radius-np.sqrt(band)
    half=diameter*.5
    blend=min(.72,.40*half)
    # On very small stickers the full flare can span the whole design.
    # Keep the specified minimum width, tapering only the extra shoulders.
    longest=max((band.shape[1]-2*pad)*sx,(band.shape[0]-2*pad)*sy)
    flare=min(1.,max(0.,longest/(2*diameter)-1.))
    for a,b in links:
        span=b-a
        length=float(np.linalg.norm(span))
        reach=half*2.15+blend+.1
        x0,y0=np.maximum(0,np.floor((np.minimum(a,b)-reach)/[sx,sy]+pad-.5)).astype(int)
        x1,y1=np.ceil((np.maximum(a,b)+reach)/[sx,sy]+pad+.5).astype(int)
        view=phi[y0:y1,x0:x1]
        yy,xx=np.ogrid[y0:y0+view.shape[0],x0:x0+view.shape[1]]
        x=(xx.astype(np.float32)-pad+.5)*sx-a[0]
        y=(yy.astype(np.float32)-pad+.5)*sy-a[1]
        t=np.clip((x*span[0]+y*span[1])/max(1e-10,length*length),0.,1.)
        # The minimum width is maintained through the center. Widen the
        # lower attachment into the core and slightly flare the upper end.
        radius_t=half*(1.+(1.12*flare)*t**2+(.12*flare)*((1-t)**3))
        link=radius_t-np.hypot(x-t*span[0],y-t*span[1])
        shoulder=np.maximum(blend-np.abs(view-link),0.)
        view[:]=np.maximum(view,link)+shoulder**2/(4*blend)
    return phi


def _link_clearances(blue,red,links,target,im,width,height,*,edited=False):
    """Measure the clear corridor around each support centerline in mm.
    A target of None measures edited joins without enforcing a minimum."""
    if not links: return []
    result=[]
    # Only the automatic outline must surround every printed pixel. Manual
    # cuts may enter the ink, but the endpoints must remain connected.
    visible=None if edited else np.asarray(im.getchannel('A'))>=128
    for family in (blue,red):
        if family is None: continue
        paths=[_CheckRing(flatten_outline(nodes,.001)) for nodes in family]
        for j,ring in enumerate(paths):
            if edited: break
            # Test every edge pixel occupied by the artwork. Flooding with
            # a polygon mask also checks islands enclosed in optional holes.
            px=ring.p*[im.width/width,im.height/height]
            mask=Image.new('1',im.size)
            ImageDraw.Draw(mask).polygon([tuple(point) for point in px.tolist()],fill=1)
            if np.any(visible & (np.asarray(mask) if j else ~np.asarray(mask))):
                # Pixel cells near the edge may be wider than the entire
                # requested offset on small images. Check their centers.
                y,x=np.where(visible & (np.asarray(mask) if j else ~np.asarray(mask)))
                for xx,yy in zip(x.tolist(),y.tolist()):
                    if ring.contains(((xx+.5)*width/im.width,(yy+.5)*height/im.height))==bool(j):
                        raise ValueError('An outline would separate part of the printed artwork')
        sizes=[]
        for a,b in links:
            if (not paths[0].contains(a) or not paths[0].contains(b) or
                    any(h.contains(a) or h.contains(b) for h in paths[1:])):
                raise ValueError('A join endpoint is outside the sticker')
            # A doubled-back segment includes the exact same points as the
            # center line, so the existing closed-polyline distance applies.
            if np.linalg.norm(a-b)<1e-6: continue
            spine=_CheckRing(np.array([a,(a+b)*.5,b]))
            width_mm=2*min(_check_distance(path,spine,math.inf) for path in paths)-.0021
            if target is not None and width_mm<target:
                raise ValueError('A join is below the desired width. Increase the join width or art size.')
            # A notch can cross the original spine while leaving material
            # around it. Its straight-line clearance then bottoms out at zero.
            sizes.append(round(max(0.,width_mm),3))
        result.append(sizes)
    return result


def _finish_joins(blue,red,links,bridge,im,width,height,draw_blue=True,draw_red=True,*,
                  edited=False,detect_gaps=False):
    """Enforce join width during generation and report it after editing.

    Ignore disabled contours when evaluating a manual edit. The virtual
    outer envelope is still used for sticker placement, never for cutting.
    Widths are returned in inner, outer order for the selected contours only.
    """
    if not links or not (draw_blue or draw_red): return blue,red,[]
    if edited:
        # Never discard a deliberately edited cutout to widen a join.
        widths=_link_clearances(blue if draw_blue else None,red if draw_red else None,
                                links,None,im,width,height,edited=True)
        return blue,red,widths
    if not detect_gaps:
        # Historically the only pockets were incidental narrow-return
        # repairs. Detected cutouts may legitimately span a larger area.
        for family in (blue,red):
            family[1:]=[hole for hole in family[1:]
                        if np.ptp(flatten_outline(hole,.002),axis=0).max()<=6.35]
    def measure():
        return _link_clearances(blue if draw_blue else None,red if draw_red else None,
                                links,bridge*25.4,im,width,height)
    try:
        widths=measure()
    except ValueError:
        if len(blue)==len(red)==1: raise
        blue,red=blue[:1],red[:1]
        widths=measure()
    return blue,red,widths


def _scatter_distances(band,x,y,r,sx,sy):
    if rust_contour and rust_contour.scatter(band,x,y,r,sx,sy):
        return
    # Subpixel distance samples. Calculate per-axis tables in batches
    # instead of allocating and squaring two arrays per contour sample.
    steps=np.arange(-r,r+1,dtype=np.float32)
    size=len(steps)
    dist=np.empty((size,size),dtype=np.result_type(steps,sx,sy))
    for start in range(0,len(x),2048):
        a=x[start:start+2048]
        b=y[start:start+2048]
        ix=np.rint(a).astype(int)
        iy=np.rint(b).astype(int)
        ax=((steps+(ix-a).astype(np.float32)[:,None])*sx)**2
        ay=((steps+(iy-b).astype(np.float32)[:,None])*sy)**2
        for i,j,dx,dy in zip(ix.tolist(),iy.tolist(),ax,ay):
            part=band[j-r:j+r+1,i-r:i+r+1]
            if part.shape!=dist.shape: raise ValueError('Insufficient margin around image')
            np.add(dx,dy[:,None],out=dist)
            np.minimum(part,dist,out=part)


@preview_cache.inner_trace
def _trace_inner(im,width,height,links=(),diameter=0.,r1=.030*25.4,*,interiors=False):
    """Dilation by a disk in physical space. Keep cutouts only on request."""
    from math import ceil
    if not 0<min(width,height)<=max(width,height)<=305:
        raise ValueError('Check physical sticker size in inches')
    pitch=max(.031,max(width,height)/3600.)
    nx,ny=[max(2,round(t/pitch)) for t in (width,height)]
    sx,sy=width/nx,height/ny
    pad=ceil(r1/min(sx,sy))+5
    r=pad-3
    if links:
        r=ceil((r1+.80)/min(sx,sy))+2
        pad=max(r+4,ceil((diameter*1.08+.9)/min(sx,sy))+5)
    if r>400 or pad>1800: raise ValueError('Artwork is too narrow at this size')
    mask=ImageOps.expand(im.getchannel('A'),1)
    # Resize in a padded frame so artwork touching an edge is also traced.
    alpha=mask.transform((nx+2*pad,ny+2*pad),Image.Transform.AFFINE,
            (im.width/nx,0,1-pad*im.width/nx,0,im.height/ny,1-pad*im.height/ny),
            Image.Resampling.BICUBIC,fillcolor=0)
    alpha=np.asarray(alpha.filter(ImageFilter.GaussianBlur(.042/pitch)),dtype=np.float32)
    x,y,dx,u,v,dy=_level_edges(alpha,127.5)
    if not len(x): raise ValueError('No visible sticker at the selected size')
    # Exact squared distances to sampled subpixel boundary, limited to a
    # narrow band around the 50 percent alpha contour.
    # Away from the artwork, the distance must exceed the requested offset
    # and the smooth blend at each end of a connector.
    band=np.full(alpha.shape,max(10.,(r1+1.)**2),dtype=np.float32)
    _scatter_distances(band,np.r_[x+dx,u],np.r_[y,v+dy],r,sx,sy)
    band[alpha>=127.5]=0
    if links:
        field=_support_field(band,sx,sy,pad,r1,links,diameter)
        level=0.
    else:
        field=band
        field*=-1
        level=-r1**2
    rings=_level_ring(field,level,interiors=interiors)
    if interiors:
        return tuple((r-pad+.5)*[sx,sy] for r in rings)
    return (rings-pad+.5)*[sx,sy]


def _parallel_outline(inner, tolerance, radius=.025*25.4):
    """Offset the *fitted* inner curve so its residuals do not add to those of
    the second fit. Bound sample sagitta and merge inside-corner intersections."""
    p=flatten_outline(inner,.0009)
    bottom=p.min(axis=0)
    extent=np.ptp(p,axis=0)
    pitch=max(.029,extent.max()/4200)
    r=int(math.ceil(radius/pitch))+2
    pad=r+3
    xy=(p-bottom)/pitch+pad
    nx,ny=np.ceil(extent/pitch).astype(int)+2*pad+1
    band=np.full((ny,nx),max(4.,(radius+1.)**2),dtype=np.float32)
    lengths=np.ceil(np.linalg.norm(p-np.roll(p,1,axis=0),axis=1)/.055).astype(int)
    ix=np.repeat(np.arange(len(p)),lengths)
    f=(np.arange(len(ix))-(lengths.cumsum()-lengths)[ix])/lengths[ix]
    samples=xy[ix-1]*(1-f[:,None])+xy[ix]*f[:,None]
    _scatter_distances(band,samples[:,0],samples[:,1],r,pitch,pitch)
    mask=Image.new('1',(int(nx),int(ny)))
    ImageDraw.Draw(mask).polygon(list(map(tuple,xy.tolist())),fill=1)
    band[np.asarray(mask)]=0
    ring=(_level_ring(-band,-radius**2)-pad)*pitch+bottom
    return fit_outline(ring,tolerance)


"""Closed outlines expressed as Silhouette cubic nodes, in millimetres."""


def flatten_outline(nodes, tolerance=.005):
    """Flatten cubics in parallel while preserving the original subdivision order."""
    if tolerance <= 0 or not np.isfinite(tolerance):
        raise ValueError("The flattening tolerance must be positive.")
    n = np.asarray(nodes, dtype=float)
    if n.ndim != 2 or n.shape[1] != 6 or not np.isfinite(n).all():
        raise ValueError("Expected finite six-coordinate Bézier nodes.")
    v=n[:,::2]+1j*n[:,1::2]
    p=v[:,0]
    q=p+v[:,2]
    r=np.roll(p+v[:,1],-1)
    end=np.roll(p,-1)
    # A segment index and the dyadic parameter of each leaf preserve
    # traversal order without scalar Python loops over individual chords.
    order=np.arange(len(p),dtype=float)
    dt=1.0
    positions=[]
    vertices=[]
    while len(order):
        chord=end-p
        norm=np.abs(chord)
        zero=(chord==0)
        safe=np.where(zero,1.,chord)
        t=(q-p)/safe
        u=(r-p)/safe
        error=norm*np.maximum(np.abs(t-np.clip(t.real,0,1)),np.abs(u-np.clip(u.real,0,1)))
        if zero.any():
            error[zero]=np.maximum(np.abs(q[zero]-p[zero]),np.abs(r[zero]-p[zero]))
        done=error<=tolerance
        positions.append(order[done])
        vertices.append(p[done])
        if done.all(): break
        active=~done
        p,q,r,end,order=(x[active] for x in (p,q,r,end,order))
        left,right,middle=(p+q)*.5,(r+end)*.5,(q+r)*.5
        l,r=(left+middle)*.5,(middle+right)*.5
        split=(l+r)*.5
        p,q,r,end=(np.concatenate(pair) for pair in
                   ((p,split),(left,r),(l,right),(split,end)))
        dt*=.5
        order=np.concatenate((order,order+dt))
    out=np.concatenate(vertices)[np.argsort(np.concatenate(positions))]
    return np.column_stack((out.real,out.imag))


def outline_is_simple(polyline):
    """Reject crossings, non-neighbor contacts and reversals, including at closure."""
    a = np.asarray(polyline, dtype=float)
    n = len(a)
    if n < 3 or not np.isfinite(a).all():
        return False
    b = np.roll(a, -1, axis=0)
    v = b-a
    length = np.hypot(*v.T)
    if length.min() < 1e-9:
        return False
    unit = v / length[:, None]
    if np.any((unit * np.roll(unit, 1, axis=0)).sum(axis=1) < -1.+1e-12):
        return False
    # Sweep along one axis, then check only pairs with intersecting bounds.
    lo, hi = np.minimum(a,b), np.maximum(a,b)
    order = np.argsort(lo[:,0])
    count = np.searchsorted(lo[order,0], hi[order,0], side='right') - np.arange(1,n+1)
    start = np.repeat(np.arange(n),count)
    stop = start+1+np.arange(len(start))-np.repeat(np.cumsum(count)-count,count)
    i, j = order[start], order[stop]
    delta = abs(i-j)
    keep = (delta > 1) & (delta != n-1) & (hi[i,1] >= lo[j,1]) & (hi[j,1] >= lo[i,1])
    i, j = i[keep], j[keep]
    def straddles(x, y):
        dx, dy = v[x].T
        k = a[y]-a[x]
        f = dx*k[:,1]-dy*k[:,0]
        h = b[y]-a[x]
        g = dx*h[:,1]-dy*h[:,0]
        return (np.minimum(f,g) <= 1e-12) & (np.maximum(f,g) >= -1e-12)
    return not np.any(straddles(i,j) & straddles(j,i))


def _fit_trace(points, tol, smooth_gain=1.):
    """Measure turns at two distances so rounded tips do not become sharp nodes."""
    p = np.asarray(points, dtype=float)
    if p.ndim != 2 or p.shape[1] != 2 or not np.isfinite(p).all():
        raise ValueError("Expected a sequence of finite x and y pairs.")
    z = p[:,0] + 1j*p[:,1]
    z = z[abs(z - np.roll(z,1)) > 1e-8]
    if len(z) < 3 or not np.isfinite(z).all():
        raise ValueError("An outline requires at least three distinct, finite points.")
    distances = np.r_[0., np.cumsum(abs(np.roll(z,-1)-z))]
    total = distances[-1]
    count = max(24, int(np.ceil(total / min(.055,max(.012,tol*.78)))))
    step = total/count
    raw = np.interp(np.arange(count)*step, distances, np.r_[z,z[0]])
    ccw = np.sign(np.imag(raw.conj()*np.roll(raw,-1)).sum())
    # Suppress pixel stair steps but keep the extrema of concave corners.
    width = max(1, min(count//12, int(round(.16/step))))
    rounds = max(1, min(10, int((min(tol*1.3,.09)/step)**2*2)))
    # Variance adds across passes of the 1:2:1 filter. Four passes give
    # twice the smoothing radius at an unchanged physical sample spacing.
    rounds = max(1, round(rounds*smooth_gain*smooth_gain))
    smooth = rust_contour.soften(raw, rounds) if rust_contour else NotImplemented
    if smooth is NotImplemented:
        smooth = raw.copy()
        for _ in range(rounds):
            smooth = (np.roll(smooth,1) + smooth*2 + np.roll(smooth,-1))*.25
    def turn(z, k):
        back, forward = z - np.roll(z,k), np.roll(z,-k) - z
        return ccw*np.angle(back.conj()*forward)
    short = turn(raw, width)
    long = turn(smooth, width*2)
    score = -(.7*short + .3*long)
    candidates = np.flatnonzero((short < -.35) & (long < -.3) & (score > .4))
    corners = []
    occupied = np.zeros(count, dtype=bool)
    for i in candidates[np.argsort(-score[candidates])]:
        if not occupied[i]:
            corners.append(int(i))
            occupied[(i+np.arange(-2*width, 2*width+1)) % count] = True
            smooth[i] = raw[i]
            for j in range(1,width+1):
                for k in ((i-j)%count,(i+j)%count):
                    smooth[k] = raw[k] + (smooth[k]-raw[k])*j/width
    return smooth, sorted(corners), width


def _fit_cubic(z, arclength, left, right, tol):
    """Least-squares tangent lengths, with closest-point reparameterization."""
    if rust_fit:
        result = rust_fit.fit_cubic(z, arclength, left, right, tol)
        if result is not NotImplemented:
            return result
    q = z-z[0]
    chord = q[-1]
    length = arclength[-1]-arclength[0]
    mid = len(q)//2
    if len(q) <= 3:
        return 0, (left*length/3, -right*length/3)
    if abs(chord) < length*.45:
        return mid, None
    t = (arclength-arclength[0])/length
    dot = (left.conjugate()*right).real
    x, y = left.conjugate(), right.conjugate()
    # Bound the handles to avoid looping or overshooting the ends of a stroke.
    best = None
    limit = tol
    for step in range(8):
        v = 1.-t
        m, n = 3.*t*v*v, -3.*v*t*t
        residual = q - chord*t*t*(3.-2.*t)
        aa, bb, ab = m@m, n@n, (m@n)*dot
        f, g = m@(residual*x).real, n@(residual*y).real
        det = aa*bb-ab*ab
        if det <= 1e-12:
            return mid, None
        alpha, beta = (bb*f-ab*g)/det, (aa*g-ab*f)/det
        lower = min(.03,length*.1)
        alpha = min(length*.72,max(lower,alpha))
        beta = min(length*.72,max(lower,beta))
        a, b = left*alpha, right*beta
        error = a*m + b*n - residual
        mag = abs(error)
        worst = int(mag.argmax())
        if mag[worst] <= limit:
            limit = mag[worst]
            best = a,-b
            if limit <= tol*.4:
                break
        elif best is not None:
            break
        if step == 7 or (step == 0 and mag[worst] > max(length*.16,tol*16)):
            break
        speed = 3.*(v*v*a + 2.*t*v*(chord-a-b) + t*t*b)
        t = np.clip(t-(error*speed.conj()).real / np.maximum(1e-14, abs(speed)**2),0.,1.)
        t = np.maximum.accumulate(t)
    if best is not None:
        return 0, best
    k = max(2,len(q)//12)
    return min(len(q)-1-k,max(k,worst)), None


def _fit_closed(z, corners, width, tol):
    """Split on the largest residual, then drop redundant smooth joins."""
    n = len(z)
    anchors = list(corners)
    if not anchors:
        anchors = [0]
    while len(anchors) < (3 if corners else 4):
        spans = np.diff(anchors + [anchors[0]+n])
        i = int(spans.argmax())
        anchors.append((anchors[i]+int(spans[i])//2)%n)
        anchors.sort()
    smooth = np.roll(z,-2*width) - np.roll(z,2*width)
    tangent = smooth/np.maximum(abs(smooth),1e-14)
    def endpoint(i, direction):
        u = z[(i+direction*width)%n]-z[i]
        w = z[(i+direction*2*width)%n]-z[i]
        v = direction * (4.*u-w)
        return v/max(abs(v),1e-14)
    first = tangent.copy()
    last = tangent.copy()
    for i in corners:
        first[i], last[i] = endpoint(i,1),endpoint(i,-1)
    z = np.tile(z,2)
    d = np.r_[0.,np.cumsum(abs(np.diff(z)))]
    if rust_fit:
        result = rust_fit.fit_closed(z, d, first, last, corners, anchors, tol)
        if result is not NotImplemented:
            return result
    attempts = {}
    def trial(i, j):
        # A merge can immediately retry the exact span that just split.
        key = i, j
        if key not in attempts:
            attempts[key] = _fit_cubic(z[i:j+1],d[i:j+1],first[i%n],last[j%n],tol)
        return attempts[key]
    segments = []
    stack = list(reversed(list(zip(anchors, anchors[1:]+[anchors[0]+n]))))
    while stack:
        i,j = stack.pop()
        split, handles = trial(i,j)
        if split:
            stack.extend(((i+split,j),(i,i+split)))
            continue
        while segments and i not in corners and len(segments)+len(stack) >= 3:
            prev = segments[-1][0]
            _, merged = trial(prev,j)
            if merged is None:
                break
            i, handles = prev, merged
            segments.pop()
        segments.append((i,handles))
    if not corners and len(segments) > 3:
        # The initial sample is arbitrary. Remove it when it splits a smooth edge.
        _, merged = trial(segments[-1][0],n+segments[1][0])
        if merged is not None:
            segments[-1] = (segments[-1][0],merged)
            segments.pop(0)
    result = []
    for k, (i,(handle,_)) in enumerate(segments):
        incoming = segments[k-1][1][1]
        result.append([z[i].real,z[i].imag,incoming.real,incoming.imag,handle.real,handle.imag])
    return np.asarray(result).tolist()


def fit_outline(points, tolerance=.06, *, smooth_gain=1.):
    """Fit a single closed loop, retrying more tightly if a narrow gap collapses."""
    if tolerance <= 0 or not np.isfinite(tolerance):
        raise ValueError("Expected a finite positive curve tolerance.")
    for tol in (tolerance,tolerance*.5,tolerance*.25):
        z,corners,width = _fit_trace(points,tol,smooth_gain)
        nodes = _fit_closed(z,corners,width,tol)
        if len(nodes) >= 3 and outline_is_simple(flatten_outline(nodes,min(.003,tol*.07))):
            return nodes
    raise ValueError("Could not fit a simple sticker contour. Widen very narrow gaps.")


"""Clearances for flattened, simple closed sticker contours in millimetres."""
import math


class _CheckRing:
    """Store contiguous runs of segments for broad-phase distance tests."""
    block = 16

    def __init__(self, poly):
        p = np.asarray(poly, dtype=np.float64)
        if p.ndim != 2 or p.shape[1] != 2 or not np.isfinite(p).all():
            raise ValueError("Expected finite XY coordinates")
        p = p[np.any(p != np.roll(p, 1, axis=0), axis=1)]
        if len(p) < 3:
            raise ValueError("Degenerate sticker contour")
        self.p = p
        q = np.roll(p, -1, axis=0)
        self.dx, self.dy = (q - p).T
        self.d2 = self.dx**2 + self.dy**2
        self.lo, self.hi = np.minimum(p, q).T, np.maximum(p, q).T
        starts = np.arange(0, len(p), self.block)
        self.blo = np.minimum.reduceat(self.lo, starts, axis=1)
        self.bhi = np.maximum.reduceat(self.hi, starts, axis=1)
        self.left, self.top = self.blo.min(axis=1)
        self.right, self.bottom = self.bhi.max(axis=1)

    def contains(self, pt):
        x, y = pt
        if not (self.left <= x <= self.right and self.top <= y <= self.bottom):
            return False
        # Half-open y intervals count a shared vertex only once.
        idx = (self.lo[1] <= y) & (y < self.hi[1])
        hits = self.p[idx, 0] + self.dx[idx] * (y-self.p[idx, 1]) / self.dy[idx]
        return bool(np.count_nonzero(hits > x) % 2)


def _check_distance(a, b, limit):
    """Return min(limit, boundary distance), including proper edge crossings."""
    if (b.left - a.right > limit or a.left - b.right > limit or
            b.top - a.bottom > limit or a.top - b.bottom > limit):
        return limit
    # A few vertex pairs give a safe initial upper bound on the true minimum.
    if math.isinf(limit):
        pa = a.p[::max(1, len(a.p)//24)]
        pb = b.p[::max(1, len(b.p)//24)]
        limit = math.sqrt(np.min(np.sum((pa[:, None] - pb)**2, axis=2)))
    # Filter the bounding boxes of runs, then their individual segments.
    ai, bi = np.nonzero((a.blo[0, :, None] <= b.bhi[0] + limit) &
                        (a.bhi[0, :, None] >= b.blo[0] - limit) &
                        (a.blo[1, :, None] <= b.bhi[1] + limit) &
                        (a.bhi[1, :, None] >= b.blo[1] - limit))
    offsets = np.arange(a.block)
    for pos in range(0, len(ai), 1024):
        ia = np.minimum(ai[pos:pos+1024, None]*a.block + offsets, len(a.p)-1)
        ib = np.minimum(bi[pos:pos+1024, None]*b.block + offsets, len(b.p)-1)
        k, s, t = np.nonzero(
            (a.lo[0, ia, None] <= b.hi[0, ib][:, None] + limit) &
            (a.hi[0, ia, None] >= b.lo[0, ib][:, None] - limit) &
            (a.lo[1, ia, None] <= b.hi[1, ib][:, None] + limit) &
            (a.hi[1, ia, None] >= b.lo[1, ib][:, None] - limit))
        if not len(k):
            continue
        i, j = ia[k, s], ib[k, t]
        x, y = (b.p[j] - a.p[i]).T
        ax, ay, bx, by = a.dx[i], a.dy[i], b.dx[j], b.dy[j]
        cross = ax*by - ay*bx
        ca, cb = ax*y - ay*x, bx*y - by*x
        if np.any((ca*(ca+cross) < 0) & (cb*(cb+cross) < 0)):
            return 0.0
        # Both chains are closed. Every endpoint is the start of one segment.
        ta = np.clip((x*ax + y*ay) / a.d2[i], 0, 1)
        tb = np.clip((-x*bx - y*by) / b.d2[j], 0, 1)
        da = np.min((x - ta*ax)**2 + (y - ta*ay)**2)
        db = np.min((x + tb*bx)**2 + (y + tb*by)**2)
        limit = min(limit, math.sqrt(min(da, db)))
    return float(limit)


def validate_sheet(inners, outers, sheet, dot, gap=1.27):
    """Validate closed, already simple rings in page coordinates. Return minima in mm."""
    if not len(outers) or len(inners) != len(outers):
        raise ValueError("Each sticker needs an inner and an outer cut")
    return _validate_placements(outers,sheet,dot,gap,inners)


def _validate_placements(outers,sheet,dot,gap,inners=None):
    """Check the outermost selected cuts and, if present, their inner cuts."""
    if not math.isfinite(gap) or gap <= 0:
        raise ValueError("Clearance must be positive")
    border = _CheckRing(sheet)
    mark = _CheckRing(dot) if dot is not None else None
    placed = []
    between = edge = dot_gap = offset = math.inf
    for n, outer in enumerate(outers, 1):
        outside = _CheckRing(outer)
        if inners is not None and inners[n-1] is not None:
            inside = _CheckRing(inners[n-1])
            offset = _check_distance(inside, outside, offset)
            if offset <= 1e-8 or not outside.contains(inside.p[0]):
                raise ValueError(f"Sticker {n} has crossing or incorrectly nested outlines")
        edge = _check_distance(outside, border, edge)
        if edge < gap-1e-9 or not border.contains(outside.p[0]):
            raise ValueError(f"Sticker {n} violates the sheet perimeter clearance ({edge:.5f} mm)")
        if mark is not None:
            dot_gap = _check_distance(outside, mark, dot_gap)
            if dot_gap <= 1e-8 or outside.contains(mark.p[0]) or mark.contains(outside.p[0]):
                raise ValueError(f"Sticker {n} overlaps the red dot")
        for m, other in enumerate(placed, 1):
            between = _check_distance(outside, other, between)
            if (between < gap-1e-9 or outside.contains(other.p[0]) or
                    other.contains(outside.p[0])):
                raise ValueError(f"Stickers {m} and {n} overlap or lack clearance ({between:.5f} mm)")
        placed.append(outside)
    return dict(sticker_gap_mm=between if len(placed)>1 else None,
                sheet_gap_mm=edge if placed else None, dot_gap_mm=dot_gap if placed and mark is not None else None,
                outline_gap_mm=offset if math.isfinite(offset) else None)


# Polygon nesting in millimetres. Sample strips conservatively, then compute
# the forbidden horizontal offsets for every pair of orientations at every
# vertical separation. Reuse those tables across multiple packing searches.

def _nest_strips(points, h, n, y0=0.0, wall=False):
    # Exact extrema of straight edges over each strip occur either at a
    # polygon vertex or at an intersection with a horizontal strip boundary.
    x, y = points.T
    y = (y - y0)/h
    xx, yy = np.roll(x,-1), np.roll(y,-1)
    reverse = yy < y
    a, b = np.where(reverse, yy, y), np.where(reverse, y, yy)
    xa, xb = np.where(reverse, xx, x), np.where(reverse, x, xx)
    first = np.maximum(0, np.floor(a).astype(int))
    stop = np.minimum(n, np.floor(b).astype(int)+1)
    lengths = np.maximum(0, stop-first)
    k = np.repeat(np.arange(len(a)), lengths)
    row = first[k] + np.arange(len(k)) - (lengths.cumsum()-lengths)[k]
    slope = np.divide(xb-xa,b-a,out=np.zeros_like(xa),where=b>a)
    left = xa[k] + slope[k]*np.maximum(0,row-a[k])
    right = xb[k] - slope[k]*np.maximum(0,b[k]-row-1)
    low = np.minimum(left,right)
    high = np.maximum(left,right)
    if wall:
        # The calibrated stepped sheet straddles its vertical midline.
        # Keep the more restrictive side of each corner and sloping edge.
        cx=(x.min()+x.max())*.5
        l=np.full(n,-np.inf)
        r=np.full(n,np.inf)
        sel=high<=cx
        np.maximum.at(l,row[sel],high[sel])
        sel=low>=cx
        np.minimum.at(r,row[sel],low[sel])
        return l,r
    l=np.full(n,np.inf)
    r=np.full(n,-np.inf)
    np.minimum.at(l,row,low)
    np.maximum.at(r,row,high)
    return l,r

def _nest_expand(a, gap, h, pad):
    # A round clearance zone. Strips k rows apart can approach to (k-1)*h.
    left, right = a
    n=len(left)
    lo=np.full(n+2*pad,np.inf)
    hi=np.full(n+2*pad,-np.inf)
    for k in range(-pad,pad+1):
        dy=max(0,abs(k)-1)*h
        dx=(max(0,gap*gap-dy*dy))**.5
        sl=slice(pad+k,pad+k+n)
        np.minimum(lo[sl],left-dx,out=lo[sl])
        np.maximum(hi[sl],right+dx,out=hi[sl])
    return lo,hi

def _nest_offsets(wall, shape, maximum=True):
    # For each possible y of shape against wall, constrain translation in x.
    try:
        import rust_pack
    except ImportError:
        pass  # Standalone Studio3 toolkit.
    else:
        result = rust_pack.offsets(wall, shape, maximum)
        if result is not None:
            return result
    values=np.lib.stride_tricks.sliding_window_view(wall,len(shape))
    reduce=np.max if maximum else np.min
    out=np.empty(len(values))
    chunk=max(24,240000//len(shape))
    for i in range(0,len(values),chunk):
        out[i:i+chunk]=reduce(values[i:i+chunk]-shape,axis=1)
    return out

def nest(outer, sheet, gap, keepout=None):
    """Pack copies on a stepped sheet. Return (angle, tx, ty) in degrees and mm.
    Each copy is rotated about (0,0), then translated. All coordinates are mm.
    keepout optionally protects the print-only marker beside the left wall.
    """
    p=np.asarray(outer,dtype=float)
    sheet=np.asarray(sheet,dtype=float)
    if not (len(p)>=3 and np.isfinite(p).all() and gap>=0):
        raise ValueError('Expected a closed finite outline and nonnegative spacing')
    # The upper and lower sheet edges can slope slightly. Use their innermost
    # endpoints. Side wall profiles include the small stepped corners.
    x,y=sheet.T
    mid=(x.min()+x.max())*.5
    span=(x<=mid)!=(np.roll(x,-1)<=mid)
    ends=np.c_[y[span],np.roll(y,-1)[span]]
    if len(ends)!=2:
        raise ValueError('Sheet must have one top and one bottom edge')
    top,bottom=ends[np.argsort(ends.mean(axis=1))]
    y0=top.max()
    height=bottom.min()-y0
    h=max(.035, float(np.ptp(p,axis=0).max()/2000))
    gap+=.015
    n=int(height/h)
    pad=int(gap/h)+1
    if n<=0:
        return []
    left,right=_nest_strips(sheet,h,n,y0,True)
    if keepout is not None:
        _,ex=_nest_strips(np.asarray(keepout,dtype=float),h,n,y0)
        left=np.maximum(left,ex)
    # Register the top-left of each rotated bounding box with the strip grid.
    pairs=[]
    xx,yy=p.T
    angles=[]
    for angle,(X,Y) in enumerate([(xx,yy),(-yy,xx),(-xx,-yy),(yy,-xx)]):
        q=np.column_stack((X,Y))
        xy=q.min(axis=0)
        size=q.max(axis=0)-xy
        m=int(size[1]/h)+1
        if m+pad*2>n or size[0]+gap*2>np.ptp(x): continue
        raw=_nest_strips(q-xy,h,m)
        fat=_nest_expand(raw,gap,h,pad)
        pairs.append((xy,size,m,raw,fat))
        angles.append(angle*90)
    if not pairs: return []
    count=len(pairs)
    lo=np.full((count,n),np.inf)
    hi=np.full((count,n),-np.inf)
    width=np.empty((count,1))
    for i,(xy,size,m,raw,fat) in enumerate(pairs):
        width[i]=size[0]
        sl=slice(pad,n-pad-m+1)
        lo[i,sl]=_nest_offsets(left,fat[0])
        hi[i,sl]=_nest_offsets(right,fat[1],False)
    if not (lo<=hi).any(): return []
    reach=pad+max(u[2] for u in pairs)
    forbidden=np.full((count,count,2*reach+1),-np.inf)
    for i,(_,_,m,raw,fat) in enumerate(pairs):
        for j,(_,_,mj,rj,_) in enumerate(pairs):
            offsets=_nest_offsets(np.pad(fat[1],mj-1,constant_values=-np.inf),rj[0])
            forbidden[i,j,reach-pad-mj+1:reach+pad+m]=offsets

    def search(slope, bias, first=None):
        starts=lo.copy()
        result=[]
        penalty=np.arange(n)*h*slope + width*bias
        while True:
            score=starts+penalty
            score[starts>hi]=np.inf
            if not result and first is not None and np.isfinite(score[first]).any():
                i=first
                row=score[first].argmin()
            else:
                i,row=divmod(int(score.argmin()),n)
            if not np.isfinite(score[i,row]): break
            x0=starts[i,row]
            xy=pairs[i][0]
            result.append((angles[i],float(x0-xy[0]),float(y0+row*h-xy[1])))
            a,b=max(0,row-reach),min(n,row+reach+1)
            view=starts[:,a:b]
            np.maximum(view,x0+forbidden[i,:,a-row+reach:b-row+reach],out=view)
        return result
    # Prefer a clean grid in the original orientation on a tie. Allow
    # neighbouring boxes to interlock wherever their contours permit it.
    best=[]
    alignment=float("inf")
    for i,(xy,size,m,raw,fat) in enumerate(pairs):
        pitch=forbidden[i,i,reach]
        step=m+pad
        caps=np.zeros(n,dtype=int)
        ok=hi[i]>=lo[i]
        caps[ok]=1+np.floor((hi[i,ok]-lo[i,ok])/pitch).astype(int)
        totals=np.bincount(np.arange(n)%step,caps)
        count_here=int(totals.max())
        if count_here<len(best) or (count_here==len(best) and alignment==0): continue
        if count_here==0: continue
        starts=np.where(totals==count_here)[0]
        starts=starts[np.argsort(abs(starts-(n%step)*.5))]
        for start in starts:
            rows=np.arange(start,n,step)
            rows=rows[caps[rows]>0]
            lefts=lo[i,rows]
            rights=hi[i,rows]-(caps[rows]-1)*pitch
            span=max(0.,lefts.max()-rights.min()) if np.ptp(caps[rows])==0 else pitch
            if count_here==len(best) and span>=alignment: continue
            if span<pitch:
                lefts=np.clip((lefts.max()+rights.min())*.5,lefts,rights)
            else:
                lefts=(lefts+rights)*.5
            best=[(angles[i],float(xstart+j*pitch-xy[0]),float(y0+row*h-xy[1]))
                  for row,xstart in zip(rows,lefts) for j in range(caps[row])]
            alignment=span
            if not span: break
    # Vary sweep direction and starting turn. A skyline records the available
    # region along the right of the already placed copies for each y and turn.
    slopes=(0.0,.15,.5,1.0,1.7,4.0,10.0) if len(best)<=120 else (0.,1.)
    try:
        import rust_single
    except ImportError:
        trial=None  # The standalone Studio3 toolkit can run without the DLL.
    else:
        trial=rust_single.search(lo,hi,width,forbidden,h,reach,slopes,len(best))
    if trial is not None:
        if len(trial)<=len(best): return best
        return [(angles[int(i)],float(x-pairs[int(i)][0][0]),
                 float(y0+row*h-pairs[int(i)][0][1])) for i,row,x in trial]
    for slope in slopes:
        for first in range(count) if len(best)<=120 else (None,):
            trial=search(slope,1.,first)
            if len(trial)>len(best): best=trial
    return best


import math, re, uuid
import struct as st


def _png_resource(png, pixel_size, key):
    # Section 1 uses 64-bit lengths, unlike the 32-bit document. Each
    # sticker references the same PNG instead of duplicating image data.
    if not re.fullmatch(b'[0-9a-f]{32}',key): raise ValueError('Bad bitmap ID')
    pw,ph=pixel_size
    meta=pk('QQ',72,7)+b'unknown'+pk('QQQQQBQ',pw,ph,300,32,0,224,3)
    entry=pk('Q',32)+key+meta+pk('Q',len(png))+png+bytes(8)
    return b'\x01'+pk('QQQ',len(entry)+24,0,len(entry)+8)+entry


def bitmap_resource(image):
    """Serialize one RGBA bitmap and return (native resources, reference ID)."""
    import io
    payload=io.BytesIO()
    image.convert('RGBA').save(payload,format='PNG')
    key=uuid.uuid4().hex.encode('ascii')
    return _png_resource(payload.getvalue(),image.size,key),key


def bitmap_resources(images):
    """One native entry per design. Copies reuse the same texture reference."""
    entries, keys = [], []
    for image in images:
        resource, key = bitmap_resource(image)
        entries.append(resource[17:])  # Entries carry their own 64-bit length.
        keys.append(key)
    if not entries:
        raise ValueError('No artwork to embed')
    body = b''.join(entries)
    return b'\x01'+pk('QQ',len(body)+16,len(entries)-1)+body, keys


def read_bitmap_resources(data):
    """Validate every entry and index the PNGs by their native reference ID."""
    if len(data)<17 or data[0]!=1:
        raise ValueError('Invalid bitmap resource table')
    size,last_index=st.unpack_from('<QQ',data,1)
    if size!=len(data)-1 or last_index>=4096:
        raise ValueError('Invalid bitmap resource table')
    result={}
    pos=17
    for _ in range(last_index+1):
        if pos+8>len(data):
            raise ValueError('Missing bitmap resource')
        length=st.unpack_from('<Q',data,pos)[0]
        if length<169 or length>len(data)-pos:
            raise ValueError('Invalid bitmap resource size')
        entry=b'\x01'+pk('QQ',length+16,0)+data[pos:pos+length]
        key,dims,png=read_bitmap_resource(entry)
        if key in result:
            raise ValueError('Duplicate bitmap reference')
        result[key]=(dims,png)
        pos+=length
    if pos!=len(data):
        raise ValueError('Unexpected trailing bitmap resources')
    return result


def read_bitmap_resource(data):
    """Read the single shared PNG in a generated sticker document."""
    n=len(data)
    if n<186 or data[0]!=1 or st.unpack_from('<4Q',data,1)!=(n-1,0,n-17,32):
        raise ValueError('Invalid bitmap resource table')
    key=data[33:65]
    offset=65+st.unpack_from('<Q',data,65)[0]
    if not re.fullmatch(b'[0-9a-f]{32}',key) or not 81<=offset<=n-49:
        raise ValueError('Invalid bitmap resource header')
    length=st.unpack_from('<Q',data,offset)[0]
    png=data[offset+8:offset+8+length]
    if offset+16+length!=n or not png.startswith(b'\x89PNG\r\n\x1a\n') or png[-8:]!=b'IEND\xaeB\x60\x82':
        raise ValueError('Truncated bitmap resource')
    size=st.unpack_from('>II',png,16)
    if offset==137 and size!=st.unpack_from('<QQ',data,88):
        raise ValueError('Bitmap resource dimension mismatch')
    return key,size,png


def _bitmap_style(key):
    # Type 5 is Studio's referenced image fill. Preserve both identity
    # texture matrices from the example. No stroke, and explicitly No Cut.
    if not re.fullmatch(b'[0-9a-f]{32}',key): raise ValueError('Bad bitmap ID')
    identity=pk('B9f',1,1,0,0,0,1,0,0,0,1)
    rounded=string(b'rounded')
    texture=b'\x05'+string(key)+bytes(12)+pk('BBB3fBBB',8,0,4,1,1,0,0,1,0)+identity*2
    header=STYLE[:10]+cut_command('ignore')+b'\0'+rounded+b'\x01'+rounded
    return block(header+texture+STYLE[141:329])+STYLE[329:]


def bitmap_record(key,x,y,width,height,name,serial,angle=0,*,pixel_size):
    """Place a print-only PNG. Rotate clockwise in degrees around its top left.

    The editable polygon is in source pixels. Its transform and display copy
    both map these corners to the page in millimeters. The transparent PNG
    supplies the silhouette without introducing a third traced contour.
    """
    pw,ph=pixel_size
    if min(pw,ph,width,height)<=0 or not all(map(math.isfinite,(x,y,width,height,angle))):
        raise ValueError('Invalid bitmap placement')
    t=math.radians(angle)
    c0,s0=math.cos(t),math.sin(t)
    a,b,c,d=st.unpack('<4f',pk('4f',c0*width/pw,-s0*height/ph,s0*width/pw,c0*height/ph))
    x,y=st.unpack('<2f',pk('2f',x,y))
    verts=((0,0),(pw,0),(pw,ph),(0,ph))
    local=geometry([(True,[_node(u,v) for u,v in verts])])[0]
    page=geometry([(True,[_node(x+a*u+b*v,y+c*u+d*v) for u,v in verts])])[1]
    hx,hy,kx,ky=a*pw/2,c*pw/2,b*ph/2,d*ph/2
    tr=pk('15fIB',a,b,x,c,d,y,0,0,1,x+hx+kx,y+hy+ky,hx,hy,kx,ky,2,1)
    prop=block(b'\x02'+lp(b'\0'+_bitmap_style(key))+local)
    tail=pk('BQ',1,serial)+block(bytes(8))+string(name.encode('utf-8'))+bytes(4)
    tail+=string(uuid.uuid4().hex.encode('ascii'))+bytes(12)+last(0)+bytes(8)
    return block(b'\0'+prop+tr+page+tail)


def bitmap_info(rec):
    """Return (key, pixel width, pixel height, clockwise degrees), or None."""
    if rec[11]!=2: return None
    pos=48 if rec[23] else 32
    pos=(end(rec,pos) if rec[pos] else pos+1)+1
    for _ in range(2): pos=_read_string(rec,pos)[1]+1
    pos-=1
    if rec[pos]!=5: return None
    key,_=_read_string(rec,pos+1)
    if not re.fullmatch(b'[0-9a-f]{32}',key): raise ValueError('Malformed PNG reference')
    at=end(rec,6)
    a,b,x,c,d,y=st.unpack_from('<6f',rec,at)
    i=12+u(rec,12)
    local=read_geometry(rec[i:at],True)
    page=read_geometry(rec[at+65:end(rec,at+65)],False)
    if len(local)!=1 or len(page)!=1 or not local[0][0] or not page[0][0]:
        raise ValueError('Invalid PNG frame')
    pts,display=local[0][1],page[0][1]
    if len(pts)!=len(display) or any(math.hypot(x+a*u+b*v-X,y+c*u+d*v-Y)>.001
            for (u,v,*_),(X,Y,*_) in zip(pts,display)):
        raise ValueError('Bitmap transform disagrees with display copy')
    x0,y0,x1,y1=bounds(local)
    return bytes(key),round(x1-x0),round(y1-y0),math.degrees(math.atan2(c,a))


import base64
import zlib
import uuid

# Type-5 group style from the three-child group in StickerExample. The group
# has a normal Cut command but no geometry. Only its children own cut paths.
_GROUP_STYLE = zlib.decompress(base64.b85decode(
    b'c-mu3WMp7q0OAIF1~@>l88v|fGY}`2mVhYd(h`t*1CW|oGbO<os-7K)i}FkJQc_bGk=O`Rfwpikus~EpZD2&V8P#?;pEy;Rf'
    b'RO`8{09PFAnlTxmROooqTrKQnOZb$s;K>v#me@pR%*hWW6v}Br2S>zNmvX*HJlM$5@Z9Mo0c}i30;Q~0|CH@&S6AX0RX^OFUt'))


def group_children(rec):
    """Return native child records in paint order, checking their full extent."""
    if len(rec)<24 or rec[11]!=5 or end(rec,0)!=len(rec):
        raise ValueError('Expected a Studio group')
    tr=end(rec,6)
    at=12+u(rec,12)
    if at<17 or at+9>tr or end(rec,at)!=tr-6 or tr+66>=len(rec):
        raise ValueError('Invalid group child table')
    count=u(rec,at+5)+1
    at+=9
    children=[]
    for _ in range(count):
        if at>=tr-6:
            raise ValueError('Invalid group child count')
        stop=end(rec,at)
        if stop>tr-6 or stop-at<12:
            raise ValueError('Invalid group child length')
        children.append(rec[at:stop])
        at=stop
    if at!=tr-6 or rec[tr+65]!=0:
        raise ValueError('Unexpected group geometry')
    return children


def _group_bounds(rec):
    if len(rec)<12 or end(rec,0)!=len(rec):
        raise ValueError('Invalid child object')
    if rec[11]==5:
        return _group_envelope(group_children(rec))
    pos=end(rec,6)+65
    return bounds(read_geometry(rec[pos:end(rec,pos)],False))


def _group_envelope(children):
    boxes=[_group_bounds(child) for child in children]
    if not boxes:
        raise ValueError('A group needs at least one child')
    return tuple(fn(row) for fn,row in zip((min,min,max,max),zip(*boxes)))


def group_record(children,name,serial,*,line=None):
    """Make an editable group from records already placed in page coordinates.

    Each child retains its own stroke, action, transform, ID and page geometry.
    The group has an identity transform and no separate drawable path.
    """
    children=list(children)
    a,b,c,d=_group_envelope(children)
    # Preserve the rounded stroke properties and optional style extension.
    stop=end(_GROUP_STYLE,0)
    props=block(_GROUP_STYLE[5:6]+ink(line)+_GROUP_STYLE[23:stop])+_GROUP_STYLE[stop:]
    table=block(last(len(children))+b''.join(children))
    data=block(b'\x05'+lp(b'\0'+props)+table+pk('BBf',0,0,1))
    tr=pk('15fIB',1,0,0,0,1,0,0,0,1,(a+c)/2,(b+d)/2,(c-a)/2,0,0,(d-b)/2,2,0)
    tail=pk('BQ',1,serial)+block(bytes(8))+string(name.encode('utf-8'))+bytes(4)
    tail+=string(uuid.uuid4().hex.encode('ascii'))+bytes(12)+last(0)+bytes(8)
    return block(b'\0'+data+tr+b'\0'+tail)


# All distances below are in millimeters. The trim threshold affects a
# single toolpath, never the gap between stickers or the outline offsets.
SMOOTH_GAIN = 2.0  # shared by initial smoothing, redraw and brush fits
SELF_GAP = .025*25.4  # legacy default
POCKET_AREA = (.125*25.4)**2   # separate minimum for retained pockets
_CHORD_ERR = .00045
_TRIM = ContextVar('sticker_trim_thou', default=25)


def check_trim(value):
    if type(value) is not int or not 0 <= value <= 100:
        raise ValueError('Choose a trim distance from 0.000 to 0.100 in in steps of 0.001 in.')
    return value


def trim_thou():
    return _TRIM.get()


def self_gap_mm():
    return trim_thou()/1000*25.4


@contextmanager
def trim_distance(value):
    """Scope all nested fits and validations to one job, including failed jobs."""
    token = _TRIM.set(check_trim(value))
    try:
        yield
    finally:
        _TRIM.reset(token)


def trim_job(function):
    @wraps(function)
    def run(req,*args,**kwargs):
        with trim_distance(req.get('trim',25)):
            return function(req,*args,**kwargs)
    return run


def _trim_sheet(function):
    @wraps(function)
    def run(*args,**kwargs):
        with trim_distance(kwargs.get('trim',25)):
            return function(*args,**kwargs)
    return run


def _area(poly):
    p=np.asarray(poly)
    return float(.5*np.sum(p[:,0]*np.roll(p[:,1],-1)-p[:,1]*np.roll(p[:,0],-1)))


def _sample_cut(nodes):
    """Bound distance to each chord from the second derivative, saving the
    original Bezier parameter for exact subdivision at either end of a repair."""
    a,b,c,d=np.asarray(list(components([(True,nodes)]))).transpose(1,0,2)
    norm=lambda v:np.linalg.norm(v,axis=1)
    bend=6*np.maximum(norm(a-2*b+c),norm(b-2*c+d))
    per=np.maximum(np.sqrt(bend/(8*_CHORD_ERR)),(norm(b-a)+norm(c-b)+norm(d-c))/.12)
    n=np.maximum(1,np.ceil(per).astype(int))
    j=np.repeat(np.arange(len(n)),n)
    f=(np.arange(len(j))-np.repeat(n.cumsum()-n,n))/n[j]
    t=f[:,None]
    p=bez(a[j],b[j],c[j],d[j],t)
    ok=norm(p-np.roll(p,1,axis=0))>1e-9
    return p[ok],(j+f)[ok]


def _cut_contact(nodes):
    """Look for narrow returns on one closed cut. Ignore the neighbors on
    ordinary corners. Detect a genuine local minimum even on a short turn."""
    gap=self_gap_mm()
    if gap==0: return None
    p,par=_sample_cut(nodes)
    v=np.roll(p,-1,axis=0)-p
    length=np.linalg.norm(v,axis=1)
    arc=np.r_[0.,np.cumsum(length)]
    par=np.r_[par,par[0]+len(nodes)]
    r=gap+2*_CHORD_ERR+.00006
    # Segment blocks avoid a dense N by N distance matrix. The closest
    # approach on a pair of noncrossing chords involves at least one vertex.
    ring=_CheckRing(p)
    if rust_contact:
        native=rust_contact.find(ring,p,par,arc,length,gap,r)
        if native is not NotImplemented:
            return native
    block=ring.block
    ai,bi=np.nonzero((ring.blo[0,:,None]<=ring.bhi[0]+r)&
                     (ring.bhi[0,:,None]>=ring.blo[0]-r)&
                     (ring.blo[1,:,None]<=ring.bhi[1]+r)&
                     (ring.bhi[1,:,None]>=ring.blo[1]-r))
    step=np.arange(block)
    chosen=None
    dot=lambda a,b:np.einsum('ij,ij->i',a,b)
    for start in range(0,len(ai),768):
        ia=np.minimum(ai[start:start+768,None]*block+step,len(p)-1)
        ib=np.minimum(bi[start:start+768,None]*block+step,len(p)-1)
        k,a,b=np.nonzero((p[ia,0,None]<=ring.hi[0,ib][:,None]+r)&
                         (p[ia,0,None]>=ring.lo[0,ib][:,None]-r)&
                         (p[ia,1,None]<=ring.hi[1,ib][:,None]+r)&
                         (p[ia,1,None]>=ring.lo[1,ib][:,None]-r))
        i,j=ia[k,a],ib[k,b]
        t=np.clip(dot(p[i]-p[j],v[j])/ring.d2[j],0,1)
        u=p[j]+v[j]*t[:,None]-p[i]
        dist=dot(u,u)
        ds=(arc[j]+t*length[j]-arc[i])%arc[-1]
        detour=np.minimum(ds,arc[-1]-ds)
        # An ordinary corner or a continuous bend also has many nearby
        # neighbors. A nonlocal return travels at least pi times the gap,
        # or has a common normal (a bottleneck) between its two sides.
        eligible=(dist<=r*r)&(detour>gap)
        if not np.any(eligible): continue
        # Only separated segments can form a return. Skip nearby samples
        # on ordinary bends before calculating their tangent projections.
        i,j,t,u,dist,ds,detour=(value[eligible] for value in (i,j,t,u,dist,ds,detour))
        minimum=((dot(v[i-1],u)>=-1e-12)&(dot(v[i],u)<=1e-12)&
                 ((t>0)|(dot(v[j-1],u)<=1e-12))&
                 ((t<1)|(dot(v[(j+1)%len(p)],u)>=-1e-12)))
        # Suppress extensions that simply run back along the same edge
        # beyond the lip of a slot. At least one genuine face must oppose
        # the projection. This also handles flat lips with collinear sides.
        slant=.82*np.sqrt(dist)
        facing=((dot(v[i-1],u)>=-slant*length[i-1])&
                (dot(v[i],u)<=slant*length[i]))
        j1=(j+1)%len(p)
        facing &= ((t>0)|(dot(v[j-1],u)<=slant*length[j-1]))&((t<1)|(dot(v[j1],u)>=-slant*length[j1]))
        facing &= (dot(v[j],u)>=-slant*length[j])&(dot(v[j],u)<=slant*length[j])
        use=((detour>=math.pi*gap)&facing)|minimum
        if not np.any(use): continue
        # The longest bypass spans the mouth of a tight slot. Closing it
        # once also removes the near-parallel run down to the end of the slot.
        m=np.argmax(np.where(use,detour,-1))
        if chosen is None or detour[m]>chosen[0]:
            x=par[i[m]]
            y=par[j[m]]+t[m]*(par[j[m]+1]-par[j[m]])
            if ds[m]>arc[-1]*.5: x,y=y,x
            chosen=(float(detour[m]),float(x),float(y),
                    float(np.sqrt(dist[m])),(p[i[m]]+.5*u[m]))
    if chosen is None: return None
    span,x,y,width,center=chosen
    return (x,y,width,center,ring.contains(center),p,par,arc)


def _split_cubic(c,t):
    a,b,d,e=c
    u,v,w=(1-t)*a+t*b,(1-t)*b+t*d,(1-t)*d+t*e
    m,n=(1-t)*u+t*v,(1-t)*v+t*w
    mid=(1-t)*m+t*n
    return np.array((a,u,m,mid)),np.array((mid,n,w,e))


def _bridged_path(nodes,first,last,handle=.46):
    """Keep the forward arc from first to last and close with a short
    tangent-matched cubic. Only the two cut segments change control points."""
    pieces=np.array(list(components([(True,nodes)])))
    n=len(nodes)
    first%=n
    last%=n
    if last<=first: last+=n
    result=[]
    for k in range(math.floor(first),math.ceil(last)):
        c=pieces[k%n]
        lo=max(0.,first-k)
        hi=min(1.,last-k)
        if hi-lo<1.e-8: continue
        if hi<1.: c=_split_cubic(c,hi)[0]
        if lo>0.: c=_split_cubic(c,lo/hi)[1]
        result.append(c)
    if not result: raise ValueError('Vanishing cut arc')
    def direction(path):
        for v in path[1:]-path[0]:
            length=np.linalg.norm(v)
            if length>1.e-9: return v/length
        raise ValueError('Zero-length cut segment')
    a=result[-1][-1]
    b=result[0][0]
    scale=np.linalg.norm(b-a)*handle
    result.append(np.array((a,a-direction(result[-1][::-1])*scale,
                            b-direction(result[0])*scale,b)))
    c=np.array(result)
    return np.column_stack((c[:,0],np.roll(c[:,2],1,axis=0)-c[:,0],c[:,1]-c[:,0])).tolist()


def _cut_shift(t,delta,par,arc):
    """Walk along the flattened arc in physical units, including across node 0."""
    s=np.interp(t,par,arc)
    return float(np.interp((s+delta)%arc[-1],arc,par))


def _bridge_trial(nodes,contact,trim=.04,handle=.46):
    x,y,width,center,solid,p,par,arc=contact
    left=_cut_shift(x,-trim,par,arc)
    right=_cut_shift(y,trim,par,arc)
    return _bridged_path(nodes,right,left,handle)


def _seal_waist(nodes,contact):
    """A pinch across solid artwork needs more material on either side.
    Union a local disk into the silhouette instead of cutting across the art."""
    _,_,_,center,_,poly,_,_=contact
    radius=self_gap_mm()*1.15
    base=np.minimum(poly.min(0),center-radius)
    extent=np.maximum(poly.max(0),center+radius)-base
    # Pillow expects a Python scalar radius even on large artwork.
    pitch=max(.012,float(extent.max())/6000)
    size=np.ceil(extent/pitch).astype(int)+9
    canvas=Image.new('L',tuple(map(int,size)))
    draw=ImageDraw.Draw(canvas)
    draw.polygon([tuple(pt) for pt in np.round((poly-base)/pitch+4).astype(int).tolist()],fill=255)
    draw.ellipse(tuple(np.rint((np.r_[center-radius,center+radius]-np.tile(base,2))/pitch+4).astype(int).tolist()),fill=255)
    field=np.asarray(canvas.filter(ImageFilter.GaussianBlur(.022/pitch)),dtype=np.float32)
    ring=(_level_ring(field,127.5)-4)*pitch+base
    return fit_outline(ring,.021)


def _pocket_is_safe(nodes,main,others=()):
    """Reject tiny, self-crossing or insufficiently separated remnant cuts."""
    poly=flatten_outline(nodes,.002)
    if abs(_area(poly))<POCKET_AREA or np.ptp(poly,axis=0).min()<2*self_gap_mm():
        return False
    return _safe_hole(nodes,main,others)


def _safe_hole(nodes,main,others=(),*,refs=None):
    """Check a cutout. Share flattened neighbors only within one unchanged family."""
    poly=flatten_outline(nodes,.002)
    gap=self_gap_mm()
    if (abs(_area(poly))<.7*gap**2 or np.ptp(poly,axis=0).min()<gap-.002
            or not outline_is_simple(poly) or _cut_contact(nodes) is not None):
        return False
    hole=_CheckRing(poly)
    if refs is None: refs={}
    for j,neighbor in enumerate([main]+list(others)):
        key=id(neighbor)
        if key not in refs:
            refs[key]=_CheckRing(flatten_outline(neighbor,.002))
        ref=refs[key]
        if (ref.contains(poly[0])!=(j==0) or hole.contains(ref.p[0]) or
                _check_distance(ref,hole,gap+.006)<gap+.005):
            return False
    return True


def _safe_holes(family):
    refs={}
    return all(_safe_hole(hole,family[0],family[1:i],refs=refs)
               for i,hole in enumerate(family[1:],1))


def _kept_pocket(nodes,contact,main):
    x,y,_,_,_,p,par,arc=contact
    span=(np.interp(y,par,arc)-np.interp(x,par,arc))%arc[-1]
    # Even the whole bypass plus the bridge cannot surround the minimum area.
    gap=self_gap_mm()
    if (span+gap)**2<4*math.pi*POCKET_AREA: return None
    off=(par[:-1]-x)%len(nodes)
    raw=p[off<(y-x)%len(nodes)]
    if len(raw)<3 or abs(_area(raw))<POCKET_AREA: return None
    # Trim both sides of the narrow neck into the open part of the pocket.
    # Leave enough space between the new opposing ends of the two cuts.
    for step in np.arange(gap*1.95,span*.5,.18):
        a=_cut_shift(x,step,par,arc)
        b=_cut_shift(y,-step,par,arc)
        def pos(t):
            return np.array([np.interp(t,par,np.r_[v,v[0]]) for v in p.T])
        if np.linalg.norm(pos(a)-pos(b))<gap+.025: continue
        pocket=_bridged_path(nodes,a,b,.32)
        area=_area(flatten_outline(pocket,.003))
        if abs(area)<POCKET_AREA or area*_area(p)>=0: break
        if _pocket_is_safe(pocket,main): return pocket
    return None


def merge_close_runs(nodes):
    """Return the corrected exterior, followed by any safe large interior cuts.

    Test the two colors separately. Subdivide exactly at both ends of an
    exterior slot and discard the narrow double-back. A nearby red line
    never triggers a merge with a blue line.
    """
    main=nodes
    holes=[]
    previous=None
    for _ in range(max(12,2*len(nodes))):
        contact=_cut_contact(main)
        if contact is None:
            retained=[]
            for pocket in holes:
                if _pocket_is_safe(pocket,main,retained):
                    retained.append(pocket)
            return [main]+retained
        x,y,width,center,solid,poly,par,arc=contact
        if solid:
            main=_seal_waist(main,contact)
            previous=None
            continue
        # For a very convoluted outline the shorter arc may be the body.
        # Always keep the exterior with the original winding and larger area.
        original=_area(poly)
        reverse=(y,x,width,center,False,poly,par,arc)
        solved=False
        for gate in (contact,reverse):
            for trim,handle in ((.04,.46),(.10,.34),(.20,.25),(.035,0.)):
                curve=_bridge_trial(main,gate,trim,handle)
                if len(curve)<3: continue
                check=flatten_outline(curve,.001)
                if (_area(check)*np.sign(original)<abs(original)-.002 or
                        not outline_is_simple(check)): continue
                key=tuple(center.round(3))
                if key==previous: continue
                keep=_kept_pocket(main,gate,curve)
                if keep is not None: holes.append(keep)
                main=curve
                previous=key
                solved=True
                break
            if solved: break
        if not solved:
            raise ValueError('Could not bridge a narrow return without crossing artwork')
    raise ValueError('Unresolved narrow cut return. Check the artwork near the smallest details.')


def _cut_families(inner,outer,outer_mm=.025*25.4):
    """Keep the original red offset unless its own geometry needs a repair
    or it would intersect a corrected blue contour."""
    blue=merge_close_runs(inner)
    red=merge_close_runs(outer)
    def ring(nodes): return _CheckRing(flatten_outline(nodes,.002))
    a,b=ring(blue[0]),ring(red[0])
    # Color-to-color spacing is an independent setting. Trim only
    # governs a return of one toolpath toward itself.
    minimum=outer_mm-.064
    if not b.contains(a.p[0]) or _check_distance(a,b,outer_mm+.1)<minimum:
        red=merge_close_runs(_parallel_outline(blue[0],.022,outer_mm))
    # An enclosed red path must remain completely outside the printed
    # sticker body, or within a retained blue pocket.
    keep=[red[0]]
    for loop in red[1:]:
        pocket=ring(loop)
        if a.contains(pocket.p[0]) and not any(ring(h).contains(pocket.p[0]) for h in blue[1:]):
            continue
        if any(_check_distance(ring(h),pocket,outer_mm+.1)<minimum for h in blue):
            continue
        keep.append(loop)
    return blue,keep


def _missing_insets(inner,outer):
    """Count interior cuts too small for a safe second pass at this spacing."""
    if len(inner)<2: return 0
    if len(outer)<2: return len(inner)-1
    starts=[path[0][:2] for path in outer[1:]]
    def paired(hole):
        ring=_CheckRing(flatten_outline(hole,.002))
        return any(ring.contains(p) for p in starts)
    return sum(1 for hole in inner[1:] if not paired(hole))


# Calibration is the one open-path layout accepted by Print and Cut.
# Match both native geometries and every frame, independently of the filename.
# 508 cutter steps per inch. Reserve the full +/-20-step shift at the
# registered edges and let adjacent crosses have opposite corrections.
# With 7 more steps at the edge and 5 between shifted tips, 1388 is the
# largest whole-step half-arm: (3048-200-27-45)/2.
REGISTRATION_ARM = 1388
REGISTRATION_SIDE = 5.5
def _cross_centers(near):
    far = 12-near
    return ((near,near),(far,near),(6,6),(near,far),(far,far))


REGISTRATION_CENTERS = _cross_centers(1615/508)
# Letter uses the same cutter grid and +/-20-step correction allowance.
REGISTRATION_LETTER_CENTERS = tuple((x/508,y/508) for x,y in
    ((1170,1480),(3148,1480),(2159,2794),(1170,4108),(3148,4108)))
REGISTRATION_LETTER_ARM = 943
REGISTRATION_LETTER_SIDE = 3.75


def cross_layout(paper='12x12'):
    page_inches(paper)
    if paper=='letter':
        return REGISTRATION_LETTER_CENTERS,REGISTRATION_LETTER_ARM,REGISTRATION_LETTER_SIDE
    return REGISTRATION_CENTERS,REGISTRATION_ARM,REGISTRATION_SIDE


def registration_cross(cx,cy,arm=REGISTRATION_ARM):
    """Two separate open line segments in millimeters. Centers in inches."""
    a=arm/508
    return [(False,[_node((cx+i)*25.4,(cy+j)*25.4) for i,j in ends])
            for ends in (((-a,0),(a,0)),((0,-a),(0,a)))]


def registration_crosses(doc):
    return registration_arm(doc)!=0


def registration_arm(doc):
    # Accept only complete layouts for this page size.
    if b'Registration cross 1' not in doc:return 0
    paper=paper_of(doc)
    centers,arm,side=cross_layout(paper)
    if _match_cross_layout(doc,centers,arm,side):
        return arm
    if paper=='12x12' and _match_cross_layout(doc,_cross_centers(2.5),635,3.5):
        return 635
    return 0


def _match_cross_layout(doc,centers,arm,side):
    if b'Registration cross 1' not in doc or _sheet_fixtures(doc)!={'red_dot'}:
        return False
    if u(doc,table_at(doc)+5)!=u(BASE_DOC,971)+len(centers)-1:
        return False
    pos=outline_at(doc)
    for n,(cx,cy) in enumerate(centers,1):
        stop=end(doc,pos)
        group=doc[pos:stop]
        if group[11]!=5 or ('Registration cross '+str(n)).encode('ascii') not in group:
            return False
        kids=group_children(group)
        if len(kids)!=2 or _stroke(kids[0])!='#0000FF' or _stroke(kids[1]) is not None:
            return False
        path,frame=kids
        if not path.startswith(cut_command('all'),48) or not frame.startswith(cut_command('ignore'),32):
            return False
        tr=end(path,6)
        local,page=geometry(registration_cross(cx,cy,arm))
        if path[12+u(path,12):tr]!=local or path[tr+65:end(path,tr+65)]!=page:
            return False
        # Fixed, unrotated 720 ppi scale image centered on the cut.
        image=bitmap_info(frame)
        scale=25.4/720
        matrix=pk('6f',scale,-0.0,(cx-side/2)*25.4,0,scale,(cy-side/2)*25.4)
        pixels=round(720*side)
        if not image or image[1:3]!=(pixels,pixels) or not frame.startswith(matrix,end(frame,6)):
            return False
        pos=stop
    tail=(BASE_DOC[end(BASE_DOC,OUTLINE_AT):DOT_AT]+PRINT_ONLY_DOT+
          BASE_DOC[end(BASE_DOC,DOT_AT):end(BASE_DOC,966)])
    return doc[pos:end(doc,table_at(doc))]==tail


def _read_sticker_groups(doc,secs,red_kiss=False,trims=None):
    """Flatten groups for the standard reader and audit nested toolpaths."""
    inner_ink,outer_ink=_sticker_colors(red_kiss)
    table=table_at(doc)
    pos=table+9
    flat=[]
    groups=[]
    ids=set()
    crosses=red_kiss and registration_crosses(doc)
    # Rear score lines have no closed interior. The rear reader verifies
    # the complete group and both open paths before they may be exempted
    # from the closed sticker checks below.
    rear=None
    if b'Sheet Maker rear 1' in doc:
        import rear_export
        rear=rear_export.read(secs)
    inner=[]
    outer=[]
    resources=None
    expected={}
    copy_trims=_copy_trims(secs[2])
    for _ in range(u(doc,table+5)+1):
        stop=end(doc,pos)
        group=doc[pos:stop]
        pos=stop
        if group[11]!=5:
            flat.append(group)
            continue
        if resources is None:
            resources=read_bitmap_resources(secs[1])
            values=trims or [trim_thou()]
            if len(values) not in (1,len(resources)):
                raise ValueError('Trim settings do not match the saved artwork')
            by_key=dict(zip(resources,values if len(values)>1 else values*len(resources)))
        q=end(group,6)
        if st.unpack_from('<9f',group,q)!=(1,0,0,0,1,0,0,0,1):
            raise ValueError('Unexpected group transform')
        name_off=end(group,q+66+9)
        name,nxt=_read_string(group,name_off)
        uid,_=_read_string(group,nxt+4)
        if not re.fullmatch(b'[0-9a-f]{32}',uid) or uid in ids:
            raise ValueError('Missing or duplicate sticker group identifier')
        ids.add(uid)
        kids=group_children(group)
        colors=tuple(_stroke(k) for k in kids)
        if colors not in ((outer_ink,inner_ink,None),(outer_ink,None),(inner_ink,None),(None,)):
            raise ValueError('Expected selected outer and inner contours followed by one print-only PNG')
        if any(not k.startswith(cut_command('all'),48) for k in kids[:-1]):
            raise ValueError('Sticker path disabled')
        image=bitmap_info(kids[-1])
        if (not image or image[0] not in resources or resources[image[0]][0]!=image[1:3] or
            not kids[-1].startswith(cut_command('ignore'),32)):
            raise ValueError('Artwork cut enabled or PNG resource mismatch')
        if expected.setdefault(image[0],colors)!=colors:
            raise ValueError('Sticker cut selections differ between copies of one design')
        distance=by_key[image[0]]
        if copy_trims is not None:
            if len(groups)>=len(copy_trims) or copy_trims[len(groups)]<distance:
                raise ValueError('Invalid trim distance for resized sticker')
            distance=copy_trims[len(groups)]
        saved=[[],[]]
        proximity=[]
        for color,k in zip(colors,kids[:-1]):
            index=0 if color==outer_ink else 1
            role='outer' if index==0 else 'inner'
            off=end(k,6)+65
            curve=read_geometry(k[off:end(k,off)],False)
            if crosses or rear:
                continue
            if not curve or not all(closed for closed,pts in curve):
                raise ValueError('Sticker cut must be closed')
            pieces=[pts for closed,pts in curve]
            saved[index]=pieces
            for j,pts in enumerate(pieces):
                poly=flatten_outline(pts,.002)
                if not outline_is_simple(poly): raise ValueError('Overlapping cut path')
                if j==0:
                    if index==0:
                        outer.append(poly)
                        inner.append(None)
                    elif saved[0]:
                        inner[-1]=poly
                    else:
                        # If outer cutting is disabled, the inner line is the
                        # outermost *saved* boundary for just this copy.
                        outer.append(poly)
                        inner.append(None)
                    with trim_distance(distance):
                        if _cut_contact(pts) is not None: proximity.append(role)
                else:
                    with trim_distance(distance):
                        if not _safe_hole(pts,pieces[0],pieces[1:j]):
                            raise ValueError('Unsafe interior cut detected on '+role)
        # The template records paths, not requested offsets. For interior
        # pockets use the measured main-outline clearance as a reference.
        if all(saved) and any(len(paths)>1 for paths in saved):
            a,b=(_CheckRing(flatten_outline(paths[0],.002)) for paths in saved)
            pocket_gap=max(.05,_check_distance(a,b,6.36)-.066)
        for oi,outer_ring in enumerate(saved[0]):
            for ii,inner_ring in enumerate(saved[1]):
                if oi==ii==0: continue
                a,b=(_CheckRing(flatten_outline(t,.002)) for t in (outer_ring,inner_ring))
                if _check_distance(a,b,pocket_gap+.01)<pocket_gap:
                    raise ValueError('Interior cut lacks clearance from the other color')
        groups.append(dict(name=name.decode(),rotation=round(image[3],4),self_gap_in=distance/1000,
                           draw_blue='#0000FF' in colors,draw_red='#FF0000' in colors,
                           outer_pockets=len(saved[0][1:]),inner_pockets=len(saved[1][1:]),
                           close_returns=proximity))
        flat.extend(kids)
    if copy_trims is not None and len(groups)!=len(copy_trims):
        raise ValueError('Trim settings do not match the saved copies')
    if pos!=end(doc,table): raise ValueError('Object table length mismatch')
    clearance={}
    guides=_sheet_guides(draw_dot='red_dot' in _sheet_fixtures(doc),paper=paper_of(doc))
    if resources is not None and set(resources)!=set(expected):
        raise ValueError('Unreferenced sticker artwork')
    if groups:
        # No distance is inferred from a missing path. For artwork-only
        # groups the virtual packing contour exists only during generation.
        clearance=_validate_placements(outer,*guides,gap=1.274,inners=inner)
    return flat,groups,ids,clearance


def _sheet_fixtures(doc):
    """Identify the two calibrated objects by their native IDs in the table."""
    table=table_at(doc)
    stop=end(doc,table)
    return {role for uid,(role,*_) in FIXTURES.items() if doc.find(uid,table+9,stop)>=0}


def _sheet_guides(draw_dot=True,paper='12x12',dot_flip=None):
    """Packing always protects the stepped print area, even without an edge cut."""
    edge,dot=base_art(True,paper)
    if draw_dot and dot_flip is not None:
        rec=dot_record(paper,dot_flip)
        at=end(rec,6)+65
        dot=(read_geometry(rec[at:end(rec,at)],False),)
    return (flatten_outline(edge[0][0][1],.001),
            flatten_outline(dot[0][0][1],.001) if draw_dot else None)


def _move_path(nodes, angle, x, y, scale=1.):
    t=math.radians(angle)
    c,s=math.cos(t)*scale,math.sin(t)*scale
    a=np.asarray(nodes,dtype=float).reshape(-1,3,2) @ np.array([[c,s],[-s,c]])
    a[:,0,:]+=[x,y]
    return a.reshape(-1,6).astype(np.float32).tolist()


def _sticker_preview(im,w,h,placements,paths,size=512,*,draw_perimeter=True,draw_dot=True,red_kiss=False,
                     paper='12x12',registration='5a',artwork=None,dot_flip=None):
    # Studio uses its own geometry on open. Render a separate anti-aliased
    # design thumbnail in section 2, leaving the embedded PNG untouched.
    import io
    media=page_inches(paper)
    scale=3*size/(max(media)*25.4)
    dims=tuple(round(size*side/max(media)) for side in media)
    canvas=Image.new('RGB',tuple(3*n for n in dims),'white')
    pen=ImageDraw.Draw(canvas)
    def draw(p,color,fill=False):
        coords=list(map(tuple,np.round(p*scale).astype(int).tolist()))
        if fill: pen.polygon(coords,fill=color)
        else: pen.line(coords+coords[:1],fill=color,width=2,joint='curve')
    sheet,dot=_sheet_guides(draw_dot,paper,dot_flip)
    inner_ink,outer_ink=_sticker_colors(red_kiss)
    if draw_perimeter: draw(sheet,inner_ink)
    if draw_dot: draw(dot,'#DF0B17',True)
    for i,((angle,x,y),(inner,outer)) in enumerate(zip(placements,paths)):
        if artwork is not None:
            im,w,h=artwork[i]
        co,si=math.cos(math.radians(angle)),math.sin(math.radians(angle))
        px=im.width/(w*scale)
        py=im.height/(h*scale)
        corners=_move_path([[a,b,0,0,0,0] for a in (0,w) for b in (0,h)],angle,x,y)
        ext=np.array(corners)[:,:2]*scale
        u,v=np.floor(ext.min(0)).astype(int)
        dx,dy=np.ceil(ext.max(0)).astype(int)-[u,v]
        ox,oy=u-x*scale,v-y*scale
        affine=(px*co,px*si,px*(co*ox+si*oy),-py*si,py*co,py*(-si*ox+co*oy))
        tile=im.transform((int(dx),int(dy)),Image.Transform.AFFINE,affine,Image.Resampling.BICUBIC)
        canvas.paste(tile,(int(u),int(v)),tile)
        for path in outer: draw(path,outer_ink)
        for path in inner: draw(path,inner_ink)
    data=io.BytesIO()
    canvas.resize(dims,Image.Resampling.LANCZOS).save(data,'PNG')
    return data.getvalue()


def _fitted_sticker(im,art_mm,overall_mm,inner_mm,outer_mm,tolerance,bridge):
    """Size the unrotated red contour using exact extrema of the fitted cubics.

    Detached islands and rounded corners can make the actual border different
    from a padded image rectangle. Refit at the corrected art size if needed.
    Scale only a small final residual, including the image and all its joins.
    """
    diameter=bridge*25.4+max(.12,2.5*tolerance)
    for attempt in range(6):
        mm=art_mm/max(im.size)
        width,height=mm*im.width,mm*im.height
        links=_support_anchors(im,width,height,diameter)
        inner=fit_outline(_trace_inner(im,width,height,links,diameter,inner_mm),tolerance)
        outer=_parallel_outline(inner,min(tolerance,.022),outer_mm)
        blue,red=_cut_families(inner,outer,outer_mm)
        corrected=[blue[0] is not inner,red[0] is not outer]
        x0,y0,x1,y1=bounds([(True,red[0])])
        extent=max(x1-x0,y1-y0)
        if overall_mm is None: break
        factor=overall_mm/extent
        # Keep the final correction below 0.2 percent of the specified
        # margins. A fresh trace preserves offsets in physical units.
        if abs(factor-1.)<=.002:
            scaled=[[(np.asarray(nodes)*factor).tolist() for nodes in family]
                    for family in (blue,red)]
            # A slight reduction must never introduce a narrow return.
            if factor>=1 or not any(_cut_contact(nodes) is not None
                                    for family in scaled for nodes in family):
                blue,red=scaled
                width*=factor
                height*=factor
                links=[(a*factor,b*factor) for a,b in links]
                break
        art_mm+=overall_mm-extent
        if not 0<art_mm<PAGE:
            raise ValueError('Increase sticker size or reduce the offsets or join width')
    else:
        raise ValueError('Could not fit this sticker size. Try a different size or narrower joins.')
    return width,height,blue,red,links,corrected


from collections import namedtuple

_Design=namedtuple('_Design','image width height inner outer draw_inner draw_outer')


def _export_sheet(designs,poses,sheet,dot,gap_mm,phase,*,blue_settings,red_settings,
                  draw_perimeter,draw_dot,red_kiss,paper,registration,trims=None):
    """Write and read back each copy with its own image, geometry and transform."""
    phase('Building Studio project')
    inner_ink,outer_ink=_sticker_colors(red_kiss)
    profiles=[red_settings,blue_settings] if red_kiss else [blue_settings,red_settings]
    inner_label,outer_label=('-'.join(map(str,profile)) for profile in profiles)
    resource,keys=bitmap_resources(d.image for d in designs)
    artwork=[]
    per_ink=[int(draw_perimeter),0,len(poses)+int(draw_dot)]
    records=[]
    paths=[]
    items=[]
    # Keep the same placement when outer contours are omitted. This virtual
    # shell is used for collision checks only and never enters the project.
    virtual=[]
    check_virtual=any(not d.draw_outer for d in designs)
    for i,pose in enumerate(poses,1):
        index,angle,x,y=pose[:4]
        scale=pose[4] if len(pose)==5 else 1.
        im,width,height,inner,outer,draw_inner,draw_outer=designs[index]
        width*=scale
        height*=scale
        key=keys[index]
        artwork.append((im,width,height))
        per_ink[0]+=draw_inner
        per_ink[1]+=draw_outer
        name=f'Sticker {i:02d}'
        serial=3000000+4*i
        if check_virtual: virtual.append(flatten_outline(_move_path(outer[0],angle,x,y,scale),.002))
        a,b=[[(True,_move_path(nodes,angle,x,y,scale)) for nodes in rings]
             for rings in (inner if draw_inner else (),outer if draw_outer else ())]
        objs=[]
        if b: objs.append((b,None,outer_ink,name+' outer '+outer_label,'all'))
        if a: objs.append((a,None,inner_ink,name+(' inner ' if red_kiss else ' kiss ')+inner_label,'all'))
        kids=[record(*obj,serial+j+1) for j,obj in enumerate(objs)]
        kids.append(bitmap_record(key,x,y,width,height,name+' PNG',serial+3,
                                  angle=angle,pixel_size=im.size))
        items.extend(objs+[(None,None,None,name+' PNG','ignore')])
        records.append(group_record(kids,name,serial))
        paths.append(tuple([flatten_outline(pts,.002) for _,pts in obj] for obj in (a,b)))
    preview=_sticker_preview(im,width,height,[v[1:4] for v in poses],paths,
                             artwork=artwork,draw_perimeter=draw_perimeter,
                             draw_dot=draw_dot,red_kiss=red_kiss,paper=paper,registration=registration)
    preview,trims=_scaled_trims(preview,poses,trims)
    blob=_assemble(items,preview,DUAL,records=records,resource=resource,
                   blue_settings=blue_settings,red_settings=red_settings,
                   draw_perimeter=draw_perimeter,draw_dot=draw_dot,red_kiss=red_kiss,
                   paper=paper,registration=registration,trims=trims)
    phase('Checking cut paths')
    info=inspect_file(blob)
    if info['paper']!=paper or info['registration']!=registration:
        raise ValueError('Saved paper or registration differs from the selection')
    count=len(poses)
    rows=info['cut_settings']['groups']
    if ([g['line'] for g in rows]!=[inner_ink,outer_ink,None] or
        [tuple(g[k] for k in ('force','speed','passes')) for g in rows[:2]]!=profiles):
        raise ValueError('Saved Tool 1 settings differ from the selected values')
    fixed=info['template_objects']
    if ('outline' in fixed)!=draw_perimeter or ('red_dot' in fixed)!=draw_dot:
        raise ValueError('Saved sheet perimeter or alignment dot differs from the selection')
    if (len(info['sticker_groups'])!=count or
        [g['objects'] for g in rows]!=per_ink):
        raise ValueError('Unexpected number of saved cut lines or print objects')
    if any(g['close_returns'] for g in info['sticker_groups']):
        raise ValueError('Narrow return found on a saved cut path. No project written.')
    minimum=(_validate_placements(virtual,sheet,dot,1.274) if virtual else info['clearance_mm'])
    if any(minimum[k] is not None and minimum[k]<gap_mm+.004
           for k in ('sticker_gap_mm','sheet_gap_mm')):
        raise ValueError('Extra curve clearance required. Try increasing the gap slightly.')
    return blob,info,minimum


@_trim_sheet
def sticker_sheet(source, size=66.01364/25.4, *, border='auto', threshold=245, aggression=50, trim=25,
                  gap=.050, tolerance=.045, bridge=.18, inner_thou=30, outer_thou=25,
                  overall_in=None, progress=None, blue_settings=BLUE_DEFAULT,
                  red_settings=RED_DEFAULT, draw_blue=True, draw_red=True,
                  smoothness=None, edits=None, draw_perimeter=True, draw_dot=True,
                  red_kiss=True, paper='12x12', registration='5a', scene=False):
    """Make a native project from one PNG, JPEG or WebP. Return (studio3 bytes, report).

    paper selects 'letter' (8.5 x 11) or '12x12'. registration selects
    'classic' (square and two L marks), '5a' (four L marks) or 'none'.
    size preserves the legacy longest artwork dimension. overall_in overrides
    it with the longest dimension of the finished outer cut. Both use inches.
    trim controls close returns in thousandths of an inch (0 disables trimming).
    aggression sets detection sensitivity from 0 to 100. The four Edge Detection
    modes default to smoothness 100. Legacy white-border jobs default to 50.
    Set inner_thou from art to inner and outer_thou from inner to outer, each in
    thousandths of an inch. progress optionally accepts phase names as text.
    blue_settings and red_settings are (force, speed, passes) for Tool 1.
    draw_blue and draw_red control sticker outlines. draw_perimeter controls
    the sheet edge. draw_dot controls the print-only red alignment dot.
    By default red cuts the inner and sheet, and blue cuts the outer.
    Set red_kiss=False for legacy blue inner and sheet cuts. Both modes preserve the
    geometry engine's edit tags ('blue' inner, 'red' outer) and inner-first
    reporting order for nodes, corrections, join widths and internal cuts.
    Disabling a color omits its geometry without rescaling the printed artwork.
    """
    def phase(name):
        if progress is not None: progress(name)
    phase('Preparing artwork')
    media=page_inches(paper)
    longest=max(media)
    if registration not in REGISTRATIONS:
        raise ValueError('Choose 5a, classic or no registration marks')
    if type(draw_blue) is not bool or type(draw_red) is not bool or type(red_kiss) is not bool:
        raise ValueError('Sticker cut switches must be on or off')
    if type(draw_perimeter) is not bool or type(draw_dot) is not bool:
        raise ValueError('Sheet perimeter and alignment dot switches must be on or off')
    blue_settings=_cut_profile(KISS_PRESET,blue_settings)[-1]
    red_settings=_cut_profile(DEFAULT_PRESET,red_settings)[-1]
    inner_ink,outer_ink=_sticker_colors(red_kiss)
    draw_inner,draw_outer=(draw_red,draw_blue) if red_kiss else (draw_blue,draw_red)
    for label,value in (('Inner',inner_thou),('Outer',outer_thou)):
        if not math.isfinite(value) or not 5<=value<=250:
            raise ValueError(f'{label} outline spacing must be 0.005 to 0.250 in')
    inner_mm,outer_mm=inner_thou/1000*25.4,outer_thou/1000*25.4
    if not math.isfinite(bridge) or not .08<=bridge<=.6:
        raise ValueError('Choose a bridge width of 0.08 to 0.60 inch')
    if not math.isfinite(gap) or not .050<=gap<longest:
        raise ValueError(f'Use a clearance of at least 0.050 inch and under {longest:g} inches')
    if not math.isfinite(tolerance) or not .005<=tolerance<=.1:
        raise ValueError('Curve tolerance must be 0.005 to 0.1 mm')
    if overall_in is None:
        if not math.isfinite(size) or not 0<size<longest:
            raise ValueError(f'Choose a positive art size smaller than {longest:g} inches')
        art_mm,overall_mm=size*25.4,None
    else:
        if not math.isfinite(overall_in) or not 0<overall_in<longest:
            raise ValueError(f'Choose a positive overall sticker size smaller than {longest:g} inches')
        overall_mm=overall_in*25.4
        art_mm=overall_mm-2*(inner_mm+outer_mm)
        if art_mm<=1.e-8:
            raise ValueError('Sticker size must exceed twice the combined outline spacing')
    im,removed=read_sticker(source,border,threshold,aggression=aggression)
    if smoothness is None:
        smoothness=default_smoothness(border)
    detect_gaps=border in EDGE_MODES[1:]
    phase('Fitting cut paths')
    import paint
    history = edits or []
    edits = paint.cut_edits(history)
    args=(im,art_mm,overall_mm,inner_mm,outer_mm,tolerance,bridge)
    if smoothness!=50 or edits or detect_gaps:
        import refine
        width,height,inner,outer,links,corrected=refine.fit(
            *args,smoothness=smoothness,edits=edits,draw_blue=draw_inner,draw_red=draw_outer,
            detect_gaps=detect_gaps)
    else:
        width,height,inner,outer,links,corrected=_fitted_sticker(*args)
    inner,outer,widths=_finish_joins(inner,outer,links,bridge,im,width,height,draw_inner,draw_outer,
                                      edited=bool(edits),detect_gaps=detect_gaps)
    phase('Arranging stickers')
    sheet,dot=_sheet_guides(draw_dot,paper)
    # Reserve room for the curve-to-chord deviation and Studio float storage.
    edge=flatten_outline(outer[0],.002)
    poses=nest(edge,sheet,25.4*gap+.008,keepout=dot)
    poses=_interlocked_rows(edge,sheet,25.4*gap+.008,dot,poses)
    if not poses: raise ValueError('No copy fits with the requested size and clearance')
    design=_Design(paint.erased(im,history),width,height,inner,outer,draw_inner,draw_outer)
    placements=[[0,float(a),float(x),float(y)] for a,x,y in poses]
    blob,info,minimum=_export_sheet([design],placements,sheet,dot,25.4*gap,phase,
            blue_settings=blue_settings,red_settings=red_settings,
            draw_perimeter=draw_perimeter,draw_dot=draw_dot,red_kiss=red_kiss,
            paper=paper,registration=registration)
    count=len(poses)
    x0,y0,x1,y1=bounds([(True,outer[0])])
    dimensions=[round((x1-x0)/25.4,6),round((y1-y0)/25.4,6)]
    if overall_in is not None and any(
            abs(max(item['width_in'],item['height_in'])-overall_in)>.00001
            for item in info['objects'] if item['line']==outer_ink):
        raise ValueError('Saved contour differs from the requested overall size')
    report=dict(copies=count,connections=len(links),red_kiss=red_kiss,
                     paper=paper,registration=registration,width_in=media[0],height_in=media[1],
                     draw_blue=draw_blue,draw_red=draw_red,smoothness=smoothness,
                     draw_perimeter=draw_perimeter,draw_dot=draw_dot,
                     blue_settings=blue_settings,red_settings=red_settings,
                     overall_in=max(dimensions),outer_size_in=dimensions,
                     bridge_target_in=bridge if links else None,join_widths_mm=widths,art_mm=[round(width,5),round(height,5)],
                     removed_white_pixels=removed,offsets_in=[inner_thou/1000,outer_thou/1000],
                     nodes=[len(inner[0])*draw_inner,len(outer[0])*draw_outer],clearance_mm=minimum,
                     self_gap_in=trim/1000,corrected=corrected,
                     missing_insets=_missing_insets(inner,outer) if draw_outer else 0,
                     interior_cuts=[(len(inner)-1)*draw_inner,(len(outer)-1)*draw_outer],
                     placements=placements,
                     rotations_deg=[a for a,x,y in poses])
    if scene:
        import sheet_scene
        report.update(sheet_scene.describe([sheet_scene.shape(design)], paper, registration,
                                           gap * 25.4, blob))
    return blob,report


def _interlocked_rows(outer,sheet,gap,keepout,best):
    """Try opposing pairs of staggered rows, leaving stepped corners clear.
    Work in millimeters. Preserve the incumbent on ties and on any failed
    wall, marker or exact edge-distance check.
    """
    p=np.asarray(outer,dtype=float)
    sheet=np.asarray(sheet,dtype=float)
    if len(best)>180 or len(p)<3 or gap<=0: return best
    lo=sheet.min(axis=0)
    hi=sheet.max(axis=0)
    center=(lo+hi)*.5
    room=hi-lo
    clearance=gap+.030
    wall=_CheckRing(sheet)
    dot=None if keepout is None else _CheckRing(keepout)

    def safe(trial):
        placed=[]
        for angle,x,y in trial:
            shape=_CheckRing(rotated[angle//90]+[x,y])
            if (not wall.contains(shape.p[0]) or
                    _check_distance(shape,wall,clearance)<gap+.003): return False
            if dot is not None and (shape.contains(dot.p[0]) or dot.contains(shape.p[0]) or
                    _check_distance(shape,dot,clearance)<gap+.003): return False
            for previous in placed:
                if (_check_distance(shape,previous,clearance)<gap+.003 or
                        shape.contains(previous.p[0]) or previous.contains(shape.p[0])):
                    return False
            placed.append(shape)
        return True

    # For each relative horizontal shift, compute the separation needed
    # between the top edges of an inverted upper copy and an upright lower
    # copy. Each lower copy must clear both upper neighbors.
    x,y=p.T
    rotated=[p,np.column_stack((-y,x)),-p,np.column_stack((y,-x))]
    mins=[q.min(axis=0) for q in rotated]
    for turn,q in enumerate(rotated):
        W,H=np.ptp(q,axis=0)
        if min(W,H)<1 or W*2+3*clearance>room[0] or H+2*clearance>room[1]:
            continue
        h=max(.034,W/1800.)
        pad=int(clearance/h)+1
        n=int(W/h)+1
        pitch=int(np.ceil((W+clearance)/h))
        dx=pitch*h
        cols=1+int((room[0]-2*clearance-W)/dx)
        if cols<2: continue
        strips=_nest_strips((q-mins[turn])[:,::-1],h,n)
        fat=_nest_expand(strips,clearance,h,pad)
        levels=H+_nest_offsets(np.pad(-fat[0],n-1,constant_values=-np.inf),
                               strips[0][::-1])
        mid=len(levels)//2
        shift=np.arange(max(1,pitch-mid),min(mid+1,pitch))
        if not len(shift): continue
        needs=np.maximum(levels[mid+shift],levels[mid+shift-pitch])
        valid=np.isfinite(needs)&(needs>0)
        if not valid.any(): continue
        k=int(np.argmin(np.where(valid,needs,np.inf)))
        cross=float(needs[k])+.055
        delta=float(shift[k]*h)
        stride=H+clearance+cross
        pairs=int((room[1]-clearance)/stride)
        if pairs<1 or pairs*(2*cols-1)<=len(best): continue
        spare=room[1]-2*clearance-(pairs*stride-clearance)
        # Distribute part of the available slack as extra clearance.
        extra=min(.12,max(0.,spare/(4*pairs)))
        cross+=extra
        stride+=extra
        x0=center[0]-(W+(cols-1)*dx)*.5
        y0=center[1]-(pairs*stride-clearance)*.5
        poses=[]
        for r in range(pairs):
            partial_top=r<(pairs+1)//2
            for row in (0,1):
                partial=partial_top if row==0 else not partial_top
                shift_x=(delta if row==0 else dx-delta) if partial else 0.
                a=(turn+2*(1-row))%4
                for col in range(cols-int(partial)):
                    tx=x0+shift_x+col*dx-mins[a][0]
                    ty=y0+r*stride+row*cross-mins[a][1]
                    poses.append((90*a,float(tx),float(ty)))
        if safe(poses): best=poses
    return best


def _next_sheet(source):
    """Keep all previous Studio projects and previews intact."""
    i=1
    while True:
        stem=source.stem+'-Sheet'+('' if i==1 else f'-{i}')
        output=source.with_name(stem+'.studio3')
        preview=source.with_name(stem+'-Preview.png')
        if not output.exists() and not preview.exists():
            return output,preview
        i+=1


def make_from_drop(sources):
    """Windows drag-and-drop entry. A file picker also supports double-click."""
    if not sources:
        try:
            from tkinter import filedialog
            sources=filedialog.askopenfilenames(title='Choose sticker artwork',filetypes=[('Sticker images','*.png *.webp *.jpg *.jpeg')])
        except Exception as exc:
            raise SystemExit('Choose a PNG, JPG or WebP image. '+str(exc))
    failed=False
    for source in map(Path,sources):
        try:
            if source.suffix.lower() not in IMAGE_SUFFIXES: raise ValueError('Expected PNG, JPG or WebP')
            print('Preparing',source.name,flush=True)
            blob,report=sticker_sheet(source)
            output,preview=_next_sheet(source)
            with output.open('xb') as dest: dest.write(blob)
            print(f"{report['copies']} stickers saved in {output}")
            with preview.open('xb') as dest: dest.write(sections(blob)[2])
            print('Design preview saved in',preview)
        except (ValueError,TypeError,OSError,OverflowError) as err:
            print(f'{source.name} skipped. {err}')
            failed=True
    if failed: raise SystemExit(1)


def main():
    import sys
    if sys.argv[1:2]==['--drop']:
        return make_from_drop(sys.argv[2:])
    parser=argparse.ArgumentParser(description='Write sticker sheets with registration marks, a cut outline and an ignored red dot. Output files must be new.')
    parser.add_argument('source',type=Path,help='PNG, JPG or WebP sticker, JSON layout or .studio3 to inspect')
    parser.add_argument('output',nargs='?',type=Path,help='New .studio3 project')
    parser.add_argument('--preview',type=Path,help='Optional new .png file with embedded preview')
    parser.add_argument('--preset',choices=(DUAL,*PRESETS),help='JSON path setting. The sheet perimeter always uses 16-8-1.')
    parser.add_argument('--paper', choices=tuple(PAPERS), help='Sticker sheet media, default 12x12')
    parser.add_argument('--registration', choices=REGISTRATIONS, help='Four-corner 5a, three-corner classic or no marks')
    sizes=parser.add_mutually_exclusive_group()
    sizes.add_argument('--size',type=float,default=66.01364/25.4,help='Longest trimmed artwork edge in inches, default 2.599')
    sizes.add_argument('--overall',type=float,help='Longest finished outer cut dimension in inches, including both outlines')
    colors=parser.add_mutually_exclusive_group()
    colors.add_argument('--red-kiss',dest='red_kiss',action='store_true',
                        help='PNG/WebP default: red inner and perimeter 38-8-1, blue outer 16-8-1')
    colors.add_argument('--legacy-blue-inner',dest='red_kiss',action='store_false',
                        help='PNG/WebP legacy layout: blue inner and perimeter 16-8-1, red outer 38-8-1')
    parser.set_defaults(red_kiss=None)
    for role,desc,default in [('inner','Art to inner',30),('outer','Inner to outer',25)]:
        opts=parser.add_mutually_exclusive_group()
        opts.add_argument('--'+role+'-in',dest=role+'_thou',metavar='INCHES',
                          type=lambda v:float(v)*1000,default=default,
                          help=f'{desc} in inches (0.005 to 0.250, default {default/1000:.3f})')
        opts.add_argument('--'+role+'-thou',type=float,help=argparse.SUPPRESS)
    parser.add_argument('--gap',type=float,default=.050,help='Minimum gap in inches, at least .050')
    parser.add_argument('--border',choices=EDGE_MODES+('auto','remove','keep'),default='none')
    parser.add_argument('--aggression',type=int,default=50,help='Edge detection aggression, 0 to 100')
    parser.add_argument('--smoothness',type=int,help='Contour smoothness, 0 to 100')
    parser.add_argument('--white',type=int,default=245,help='Near-white threshold, 0 to 255')
    parser.add_argument('--tolerance',type=float,default=.045,help='Curve fitting tolerance in mm')
    parser.add_argument('--bridge',type=float,default=.18,help='Target join width in inches for detached areas, default .18')
    args=parser.parse_args()
    try:
        if (args.paper or args.registration) and args.source.suffix.lower()=='.studio3':
            raise ValueError('Inspection reads paper and registration from the project')
        if args.red_kiss is not None and args.source.suffix.lower() not in IMAGE_SUFFIXES:
            raise ValueError('Cut color options apply to PNG, JPG or WebP sheets only')
        if args.preview and (args.preview.suffix.lower()!='.png' or args.preview.exists()):
            raise ValueError('Preview must be a new .png')
        if args.source.suffix.lower()=='.studio3':
            if args.output: raise ValueError('Inspection takes no project output')
            if args.preset: raise ValueError('Inspection reads the saved preset automatically')
            blob=args.source.read_bytes()
            print(json.dumps(inspect_file(blob),indent=2))
        else:
            if not args.output or args.output.suffix.lower()!='.studio3': raise ValueError('Specify a new .studio3 destination')
            if args.source.suffix.lower() in IMAGE_SUFFIXES:
                if args.preset: raise ValueError('Image sheets already use both presets')
                blob,report=sticker_sheet(args.source,args.size,border=args.border,threshold=args.white,
                                          aggression=args.aggression,smoothness=args.smoothness,
                                          gap=args.gap,tolerance=args.tolerance,bridge=args.bridge,
                                          paper=args.paper or '12x12',registration=args.registration or '5a',
                                          overall_in=args.overall,inner_thou=args.inner_thou,
                                          outer_thou=args.outer_thou,red_kiss=args.red_kiss is not False)
                print(json.dumps(report,indent=2))
            else:
                spec=json.loads(args.source.read_text(encoding='utf-8-sig'))
                if args.preset: spec['preset']=args.preset
                if args.paper: spec['paper']=args.paper
                if args.registration: spec['registration']=args.registration
                blob=generate(spec)
            with args.output.open('xb') as f: f.write(blob)
            print(f'Wrote {args.output} ({len(blob):,} bytes)')
        if args.preview:
            with args.preview.open('xb') as f: f.write(sections(blob)[2])
    except (ValueError,TypeError,KeyError,IndexError,AttributeError,OSError,OverflowError,st.error,subprocess.SubprocessError) as e:
        parser.error(str(e))

if __name__=='__main__':
    main()
