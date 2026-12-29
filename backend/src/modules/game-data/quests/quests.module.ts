import { Controller, Get, Injectable, Module, Param } from '@nestjs/common'
import { DatabaseModule } from '../../../common/database/database.module'
import { DatabaseService } from '../../../common/database/database.service'
import { SqliteRepository } from '../../../common/repositories/sqlite.repository'
import { CLASSIC_ERA_QUESTS } from './classic-era-quests'
import type { Quest } from './quest.model'

@Injectable()
export class QuestsService {
  private readonly repository: SqliteRepository<Quest>

  constructor(database: DatabaseService) {
    this.repository = new SqliteRepository(database, 'quests', CLASSIC_ERA_QUESTS, 'Quest')
  }

  findAll(): Quest[] { return this.repository.findAll() }
  findOne(id: string): Quest { return this.repository.findOne(id) }
  importMissing(): number { return this.repository.insertMissing(CLASSIC_ERA_QUESTS, (quest) => quest.id) }
}

@Controller('quests')
class QuestsController {
  constructor(private readonly quests: QuestsService) {}

  @Get() findAll() { return this.quests.findAll() }
  @Get(':id') findOne(@Param('id') id: string) { return this.quests.findOne(id) }
}

@Module({ imports: [DatabaseModule], controllers: [QuestsController], providers: [QuestsService] })
export class QuestsModule {}
